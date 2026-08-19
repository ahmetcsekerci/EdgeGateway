using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Field;

public sealed record RetirementDependency(string Kind, string Identity, bool Blocking, string Detail);
public sealed record ManualRetirementAnalysis(
    string Domain, string Identity, bool Exists, bool CanRetireImmediately,
    bool RequiresSignedDeployment, string AnalysisToken,
    IReadOnlyList<RetirementDependency> Dependencies, IReadOnlyList<string> Warnings);

public sealed class RetirementAnalyzeRequest
{
    public string Domain { get; set; } = string.Empty;
    public string Identity { get; set; } = string.Empty;
}

public sealed class RetirementExecuteRequest
{
    public string Domain { get; set; } = string.Empty;
    public string Identity { get; set; } = string.Empty;
    public string AnalysisToken { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string? ReplacementId { get; set; }
}

public sealed record ManualRetirementResult(
    string Domain, string Identity, DateTimeOffset RetiredAtUtc, string Actor, string Reason);

/// <summary>
/// Two-step manual retirement with dependency review. Only domains with a native,
/// immediate and rollback-aware runtime deactivation primitive are mutable live.
/// Structural/SCADA identities deliberately go through signed restart-bound deployment.
/// </summary>
public sealed class ManualRetirementService(
    ISqliteConnectionFactory db,
    IAdapterInstanceRepository adapters,
    AdapterManager adapterManager,
    AdapterTagSynchronizer tagSynchronizer,
    ITagRepository tags,
    IDataRouteRepository routes,
    IIndustrialAssetRepository assets,
    IScadaAlarmRepository alarms,
    IScadaEngineeringRepository scada,
    ConfigurationRetirementStore retirementStore,
    ILogger<ManualRetirementService> logger)
{
    private static readonly HashSet<string> ImmediateDomains = new(StringComparer.Ordinal)
    {
        ConfigurationRetirementDomains.Connections,
        ConfigurationRetirementDomains.Tags,
        ConfigurationRetirementDomains.DataRoutes,
        ConfigurationRetirementDomains.AlarmRules,
    };

    public async Task<ManualRetirementAnalysis> AnalyzeAsync(string domain, string identity, CancellationToken ct = default)
    {
        domain = NormalizeDomain(domain);
        identity = NormalizeIdentity(identity);
        var dependencies = new List<RetirementDependency>();
        var warnings = new List<string>();
        var exists = await ExistsAsync(domain, identity, ct);
        if (!exists) return Build(domain, identity, false, dependencies, warnings);

        var allTags = await tags.GetAllAsync(ct);
        var allRoutes = await routes.ListAsync(ct);
        var allAssets = await assets.ListAssetsAsync(null, ct);
        var allDevices = await assets.ListDevicesAsync(null, ct);
        var allRules = await alarms.GetRulesAsync(ct);

        switch (domain)
        {
            case ConfigurationRetirementDomains.Connections:
                foreach (var tag in allTags.Where(x => x.Enabled && string.Equals(x.AdapterInstance, identity, StringComparison.Ordinal)))
                    dependencies.Add(new("tag", tag.TagId, true, "Enabled tag acquires data through this connection."));
                foreach (var device in allDevices.Where(x => string.Equals(x.AdapterInstanceId, identity, StringComparison.Ordinal)))
                    dependencies.Add(new("device", device.Id, true, "Industrial device references this connection."));
                break;

            case ConfigurationRetirementDomains.Tags:
                foreach (var route in allRoutes.Where(x => x.Enabled && x.TagIds.Contains(identity, StringComparer.Ordinal)))
                    dependencies.Add(new("dataRoute", route.Id, true, "Enabled northbound data route publishes this tag."));
                foreach (var rule in allRules.Where(x => x.IsEnabled && string.Equals(x.TagId, identity, StringComparison.Ordinal)))
                    dependencies.Add(new("alarmRule", rule.Id, true, "Enabled alarm rule directly references this tag."));
                var package = await scada.ExportAsync(ct);
                foreach (var revision in PublishedScreenRevisions(package).Where(x => x.DocumentJson.Contains(identity, StringComparison.Ordinal)))
                    dependencies.Add(new("scadaScreen", revision.ScreenId, true, "Published SCADA content contains this tag identity."));
                break;

            case ConfigurationRetirementDomains.AlarmRules:
                if (Count("SELECT count(*) FROM alarm_events WHERE rule_id=@id AND state NOT LIKE 'Cleared%'", identity) > 0)
                    warnings.Add("This alarm rule still has open lifecycle events. The rule will be archived; event history remains intact.");
                break;

            case ConfigurationRetirementDomains.Sites:
                foreach (var asset in allAssets.Where(x => x.SiteId == identity))
                    dependencies.Add(new("asset", asset.Id, true, "Asset belongs to this site."));
                break;

            case ConfigurationRetirementDomains.Assets:
                foreach (var child in allAssets.Where(x => x.ParentId == identity))
                    dependencies.Add(new("asset", child.Id, true, "Child asset references this parent."));
                foreach (var device in allDevices.Where(x => x.AssetId == identity))
                    dependencies.Add(new("device", device.Id, true, "Device belongs to this asset."));
                foreach (var tag in allTags.Where(x => x.AssetId == identity))
                    dependencies.Add(new("tag", tag.TagId, true, "Tag belongs to this asset."));
                foreach (var rule in allRules.Where(x => x.AssetId == identity))
                    dependencies.Add(new("alarmRule", rule.Id, true, "Alarm rule references this asset."));
                var workOrders = Count("SELECT count(*) FROM work_orders WHERE asset_id=@id", identity);
                if (workOrders > 0) warnings.Add($"{workOrders} work-order record(s) reference this asset; history remains resolvable after signed retirement.");
                break;

            case ConfigurationRetirementDomains.Devices:
                foreach (var tag in allTags.Where(x => x.DeviceId == identity))
                    dependencies.Add(new("tag", tag.TagId, true, "Tag belongs to this device."));
                break;

            case ConfigurationRetirementDomains.AssetTemplates:
                foreach (var asset in allAssets.Where(x => x.TemplateId == identity))
                    dependencies.Add(new("asset", asset.Id, true, "Asset is instantiated from this template."));
                break;

            case ConfigurationRetirementDomains.ScadaScreens:
            case ConfigurationRetirementDomains.ScadaTemplates:
            case ConfigurationRetirementDomains.Layouts:
                warnings.Add("Engineering identity retirement is restart-bound and must be applied through a reviewed signed configuration package so revision/runtime state stays coordinated.");
                break;
        }

        return Build(domain, identity, true, dependencies, warnings);
    }

    public async Task<ManualRetirementResult> RetireAsync(
        string domain, string identity, string analysisToken, string reason,
        string? replacementId, string actor, CancellationToken ct = default)
    {
        var analysis = await AnalyzeAsync(domain, identity, ct);
        if (!analysis.Exists) throw new KeyNotFoundException($"{analysis.Domain} identity '{analysis.Identity}' was not found.");
        if (!TokensEqual(analysis.AnalysisToken, analysisToken))
            throw new InvalidOperationException("Retirement impact changed after review. Run impact analysis again.");
        if (analysis.RequiresSignedDeployment)
            throw new InvalidOperationException("This identity cannot be retired directly. Produce and activate a reviewed signed configuration package that omits it.");
        var blockers = analysis.Dependencies.Where(x => x.Blocking).ToList();
        if (blockers.Count > 0)
            throw new InvalidOperationException("Retirement is blocked by active dependencies: " + string.Join(", ", blockers.Select(x => $"{x.Kind}:{x.Identity}")) + ".");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5)
            throw new ArgumentException("A meaningful retirement reason is required.", nameof(reason));

        switch (analysis.Domain)
        {
            case ConfigurationRetirementDomains.Connections:
            {
                var record = await adapters.GetByIdAsync(analysis.Identity, ct)
                    ?? throw new KeyNotFoundException("Connection was not found.");
                record.Enabled = false;
                if (await adapterManager.UpdateAsync(analysis.Identity, record, ct) is null)
                    throw new InvalidOperationException("Connection could not be deactivated.");
                break;
            }
            case ConfigurationRetirementDomains.Tags:
            {
                var tag = await tags.GetByTagIdAsync(analysis.Identity, ct)
                    ?? throw new KeyNotFoundException("Tag was not found.");
                tag.Enabled = false;
                tag.Writable = false;
                if (!await tags.UpdateAsync(tag, ct)) throw new InvalidOperationException("Tag could not be deactivated.");
                await tagSynchronizer.SynchronizeAsync(ct);
                break;
            }
            case ConfigurationRetirementDomains.DataRoutes:
            {
                var route = await routes.GetAsync(analysis.Identity, ct)
                    ?? throw new KeyNotFoundException("Data route was not found.");
                route.Enabled = false;
                await routes.UpsertAsync(route, ct);
                break;
            }
            case ConfigurationRetirementDomains.AlarmRules:
            {
                var rule = await alarms.GetRuleByIdAsync(analysis.Identity, ct)
                    ?? throw new KeyNotFoundException("Alarm rule was not found.");
                rule.IsEnabled = false;
                rule.ArchivedAt = DateTimeOffset.UtcNow;
                await alarms.SaveRuleAsync(rule, ct);
                break;
            }
            default:
                throw new InvalidOperationException("Direct retirement is not supported for this domain.");
        }

        retirementStore.Retire(analysis.Domain, analysis.Identity, actor, reason, "manual", replacementId);
        logger.LogWarning("Configuration identity {Domain}/{Identity} retired by {Actor}. Reason: {Reason}", analysis.Domain, analysis.Identity, actor, reason);
        return new ManualRetirementResult(analysis.Domain, analysis.Identity, DateTimeOffset.UtcNow, actor, reason.Trim());
    }

    public IReadOnlyList<ConfigurationRetirementRecord> History() => retirementStore.List();

    private async Task<bool> ExistsAsync(string domain, string id, CancellationToken ct) => domain switch
    {
        ConfigurationRetirementDomains.Connections => await adapters.GetByIdAsync(id, ct) is not null,
        ConfigurationRetirementDomains.Tags => await tags.GetByTagIdAsync(id, ct) is not null,
        ConfigurationRetirementDomains.DataRoutes => await routes.GetAsync(id, ct) is not null,
        ConfigurationRetirementDomains.Sites => await assets.GetSiteAsync(id, ct) is not null,
        ConfigurationRetirementDomains.Assets => await assets.GetAssetAsync(id, ct) is not null,
        ConfigurationRetirementDomains.Devices => await assets.GetDeviceAsync(id, ct) is not null,
        ConfigurationRetirementDomains.AssetTemplates => await assets.GetTemplateAsync(id, ct) is not null,
        ConfigurationRetirementDomains.AlarmRules => await alarms.GetRuleByIdAsync(id, ct) is not null,
        ConfigurationRetirementDomains.ScadaScreens => await scada.GetScreenAsync(id, ct) is not null,
        ConfigurationRetirementDomains.ScadaTemplates => (await scada.GetTemplatesAsync(null, ct)).Any(x => x.Id == id),
        ConfigurationRetirementDomains.Layouts => Count("SELECT count(*) FROM scada_layouts WHERE id=@id", id) > 0,
        _ => false,
    };

    private ManualRetirementAnalysis Build(
        string domain, string identity, bool exists,
        IReadOnlyList<RetirementDependency> dependencies, IReadOnlyList<string> warnings)
    {
        var requiresSigned = exists && !ImmediateDomains.Contains(domain);
        var canImmediate = exists && ImmediateDomains.Contains(domain) && dependencies.All(x => !x.Blocking);
        var material = string.Join('|', new[] { domain, identity, exists.ToString(), requiresSigned.ToString() }
            .Concat(dependencies.OrderBy(x => x.Kind, StringComparer.Ordinal).ThenBy(x => x.Identity, StringComparer.Ordinal)
                .Select(x => $"{x.Kind}:{x.Identity}:{x.Blocking}:{x.Detail}"))
            .Concat(warnings.OrderBy(x => x, StringComparer.Ordinal)));
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
        return new ManualRetirementAnalysis(domain, identity, exists, canImmediate, requiresSigned, token, dependencies, warnings);
    }

    private int Count(string sql, string id)
    {
        using var connection = db.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", id);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static IEnumerable<ScadaScreenRevision> PublishedScreenRevisions(ScadaPackage package)
    {
        var published = package.Screens.Where(x => x.PublishedRevision.HasValue)
            .ToDictionary(x => x.Id, x => x.PublishedRevision!.Value, StringComparer.Ordinal);
        return package.Revisions.Where(x => published.TryGetValue(x.ScreenId, out var revision) && revision == x.Revision);
    }

    private static bool TokensEqual(string expected, string? actual)
    {
        if (string.IsNullOrWhiteSpace(actual) || expected.Length != actual.Length) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(actual));
    }

    private static string NormalizeIdentity(string value)
    {
        var result = (value ?? string.Empty).Trim();
        if (result.Length == 0 || result.Length > 512) throw new ArgumentException("A valid retirement identity is required.");
        return result;
    }

    public static string NormalizeDomain(string value)
    {
        var normalized = (value ?? string.Empty).Trim().Replace("-", string.Empty).Replace("_", string.Empty).ToLowerInvariant();
        return normalized switch
        {
            "connection" or "connections" => ConfigurationRetirementDomains.Connections,
            "tag" or "tags" => ConfigurationRetirementDomains.Tags,
            "dataroute" or "dataroutes" => ConfigurationRetirementDomains.DataRoutes,
            "site" or "sites" => ConfigurationRetirementDomains.Sites,
            "asset" or "assets" => ConfigurationRetirementDomains.Assets,
            "device" or "devices" => ConfigurationRetirementDomains.Devices,
            "assettemplate" or "assettemplates" => ConfigurationRetirementDomains.AssetTemplates,
            "layout" or "layouts" => ConfigurationRetirementDomains.Layouts,
            "scadascreen" or "scadascreens" => ConfigurationRetirementDomains.ScadaScreens,
            "scadatemplate" or "scadatemplates" => ConfigurationRetirementDomains.ScadaTemplates,
            "alarmrule" or "alarmrules" => ConfigurationRetirementDomains.AlarmRules,
            _ => throw new ArgumentException($"Unsupported retirement domain '{value}'."),
        };
    }
}

public static class ManualRetirementEndpoints
{
    public static void MapManualRetirementApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/retirement").RequireAuthorization(RbacPolicies.RequireAdmin);
        group.MapGet("/history", (ManualRetirementService service) => Results.Ok(service.History().ToList()));
        group.MapPost("/analyze", async (RetirementAnalyzeRequest request, ManualRetirementService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.AnalyzeAsync(request.Domain, request.Identity, ct)); }
            catch (ArgumentException ex) { return Results.BadRequest(new ErrorResponse { Error = ex.Message }); }
        });
        group.MapPost("/retire", async (RetirementExecuteRequest request, ManualRetirementService service, HttpContext http, CancellationToken ct) =>
        {
            try
            {
                var actor = http.User.FindFirstValue("sub") ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                            ?? http.User.Identity?.Name ?? "unknown";
                return Results.Ok(await service.RetireAsync(
                    request.Domain, request.Identity, request.AnalysisToken, request.Reason,
                    request.ReplacementId, actor, ct));
            }
            catch (KeyNotFoundException ex) { return Results.NotFound(new ErrorResponse { Error = ex.Message }); }
            catch (ArgumentException ex) { return Results.BadRequest(new ErrorResponse { Error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new ErrorResponse { Error = ex.Message }); }
        });
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RetirementDependency))]
[JsonSerializable(typeof(List<RetirementDependency>))]
[JsonSerializable(typeof(ManualRetirementAnalysis))]
[JsonSerializable(typeof(RetirementAnalyzeRequest))]
[JsonSerializable(typeof(RetirementExecuteRequest))]
[JsonSerializable(typeof(ManualRetirementResult))]
[JsonSerializable(typeof(ConfigurationRetirementRecord))]
[JsonSerializable(typeof(List<ConfigurationRetirementRecord>))]
internal sealed partial class ManualRetirementJsonContext : JsonSerializerContext;
