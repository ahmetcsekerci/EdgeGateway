using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Deployment;

namespace EdgeGateway.Host.Deployment;

public static class ConfigurationApplyPlanStates
{
    public const string Planned = "Planned";
    public const string CandidatePrepared = "CandidatePrepared";
    public const string ActivationQueued = "ActivationQueued";
    public const string Activated = "Activated";
    public const string ActivationFailed = "ActivationFailed";
}

public sealed record ConfigurationDomainChange(
    string Domain,
    int AddedCount,
    int RemovedCount,
    int ChangedCount,
    IReadOnlyList<string> AddedIds,
    IReadOnlyList<string> RemovedIds,
    IReadOnlyList<string> ChangedIds)
{
    public int TotalChanges => AddedCount + RemovedCount + ChangedCount;
}

public sealed record ConfigurationApplyPlan(
    int FormatVersion,
    string PlanId,
    string PackageId,
    string PackageVersion,
    string PackageSha256,
    string CurrentConfigurationSha256,
    string Actor,
    string Reason,
    DateTimeOffset PlannedAtUtc,
    string State,
    bool RequiresRestart,
    int TotalChanges,
    IReadOnlyList<string> PreflightWarnings,
    IReadOnlyList<ConfigurationDomainChange> Domains);

public sealed class ConfigurationApplyPlanRequest
{
    public string PackageId { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Produces an immutable, reviewable change set from a previously staged signed
/// package. Planning is read-only: no live repository or RuntimeConfig value is changed.
/// </summary>
public sealed class ConfigurationApplyPlanner(
    ConfigurationPackageService packages,
    IConfiguration configuration,
    TimeProvider timeProvider)
{
    public const int PlanFormatVersion = 1;
    private const string PlanFileName = "configuration-apply-plan.json";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<ConfigurationApplyPlan> PlanAsync(
        string packageId,
        string actor,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Authenticated actor is required.", nameof(actor));
        var safeId = ValidatePackageId(packageId);
        var staged = await LoadStagedPackageAsync(safeId, cancellationToken);
        var preflight = await packages.PreflightAsync(staged, cancellationToken);
        if (!preflight.Accepted)
            throw new InvalidOperationException("Staged configuration package no longer passes preflight: " + string.Join(" ", preflight.Errors));

        var current = await CaptureCurrentAsync(preflight.CurrentGatewayId, preflight.CurrentSiteId, cancellationToken);
        var currentSemantic = ConfigurationSemanticNormalizer.Normalize(current.ConfigurationJson);
        var targetSemantic = ConfigurationSemanticNormalizer.Normalize(staged.ConfigurationJson);
        var domains = ConfigurationChangeSetBuilder.Compare(currentSemantic, targetSemantic);
        var currentHash = ConfigurationChangeSetBuilder.ComputeSemanticHash(currentSemantic);
        var normalizedReason = NormalizeReason(reason);
        var plan = new ConfigurationApplyPlan(
            PlanFormatVersion,
            Guid.NewGuid().ToString("N"),
            staged.PackageId,
            staged.Version,
            staged.ConfigurationSha256.ToLowerInvariant(),
            currentHash,
            actor.Trim(),
            normalizedReason,
            timeProvider.GetUtcNow(),
            ConfigurationApplyPlanStates.Planned,
            RequiresRestart: true,
            domains.Sum(x => x.TotalChanges),
            preflight.Warnings.ToList(),
            domains);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await SavePlanAsync(plan, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
        return plan;
    }

    public async Task<ConfigurationApplyPlan?> GetPlanAsync(CancellationToken cancellationToken = default)
    {
        var path = PlanPath();
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        var plan = await JsonSerializer.DeserializeAsync(
            stream,
            ConfigurationApplyJsonContext.Default.ConfigurationApplyPlan,
            cancellationToken);
        if (plan is null || plan.FormatVersion != PlanFormatVersion)
            throw new InvalidDataException("Configuration apply plan is empty or has an unsupported format.");
        return plan;
    }

    public async Task<ConfigurationPackage> LoadPlannedPackageAsync(
        ConfigurationApplyPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var package = await LoadStagedPackageAsync(plan.PackageId, cancellationToken);
        var preflight = await packages.PreflightAsync(package, cancellationToken);
        if (!preflight.Accepted)
            throw new InvalidOperationException("Planned package no longer passes signed-package preflight: " + string.Join(" ", preflight.Errors));
        if (!string.Equals(package.ConfigurationSha256, plan.PackageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Staged package changed after apply planning. Re-plan before activation.");
        return package;
    }

    public async Task<string> CaptureCurrentSemanticHashAsync(
        ConfigurationPackage referencePackage,
        CancellationToken cancellationToken = default)
    {
        var preflight = await packages.PreflightAsync(referencePackage, cancellationToken);
        if (!preflight.Accepted)
            throw new InvalidOperationException("Reference package no longer passes signed-package preflight: " + string.Join(" ", preflight.Errors));
        var current = await CaptureCurrentAsync(preflight.CurrentGatewayId, preflight.CurrentSiteId, cancellationToken);
        var semantic = ConfigurationSemanticNormalizer.Normalize(current.ConfigurationJson);
        return ConfigurationChangeSetBuilder.ComputeSemanticHash(semantic);
    }

    public async Task SavePlanStateAsync(
        ConfigurationApplyPlan plan,
        string state,
        CancellationToken cancellationToken = default)
    {
        if (state is not (
            ConfigurationApplyPlanStates.Planned or
            ConfigurationApplyPlanStates.CandidatePrepared or
            ConfigurationApplyPlanStates.ActivationQueued or
            ConfigurationApplyPlanStates.Activated or
            ConfigurationApplyPlanStates.ActivationFailed))
            throw new ArgumentException("Unknown configuration apply plan state.", nameof(state));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var current = await GetPlanAsync(cancellationToken)
                ?? throw new InvalidOperationException("No configuration apply plan exists.");
            if (!string.Equals(current.PlanId, plan.PlanId, StringComparison.Ordinal))
                throw new InvalidOperationException("Configuration apply plan identity changed.");
            await SavePlanAsync(plan with { State = state }, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task<ConfigurationPackage> CaptureCurrentAsync(
        string gatewayId,
        string siteId,
        CancellationToken cancellationToken) =>
        packages.ExportAsync(new ConfigurationPackageExportRequest
        {
            PackageId = $"current-{Guid.NewGuid():N}",
            Version = timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss"),
            TargetGatewayId = gatewayId,
            TargetSiteId = siteId,
            MinimumSchema = ReleaseCatalog.Current.SchemaVersion,
            MaximumSchema = ReleaseCatalog.Current.SchemaVersion,
        }, cancellationToken);

    private async Task<ConfigurationPackage> LoadStagedPackageAsync(
        string packageId,
        CancellationToken cancellationToken)
    {
        var path = Path.Combine(StagingDirectory(), packageId + ".edgecfg.json");
        if (!File.Exists(path)) throw new FileNotFoundException("Staged configuration package was not found.", path);
        await using var stream = File.OpenRead(path);
        var package = await JsonSerializer.DeserializeAsync(
            stream,
            ConfigurationPackageJsonContext.Default.ConfigurationPackage,
            cancellationToken)
            ?? throw new InvalidDataException("Staged configuration package is empty or invalid.");
        if (!string.Equals(package.PackageId, packageId, StringComparison.Ordinal))
            throw new InvalidDataException("Staged package identity does not match its file name.");
        return package;
    }

    private async Task SavePlanAsync(ConfigurationApplyPlan plan, CancellationToken cancellationToken)
    {
        var path = PlanPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(
                    stream,
                    plan,
                    ConfigurationApplyJsonContext.Default.ConfigurationApplyPlan,
                    cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private string StagingDirectory()
    {
        var configured = configuration["Deployment:ConfigurationPackages:StagingDirectory"];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(ReleaseStateBootstrap.ResolveStateRoot(configuration), "configuration-packages", "staged")
            : Path.GetFullPath(configured);
    }

    private string PlanPath() => Path.Combine(
        ReleaseStateBootstrap.ResolveStateRoot(configuration),
        "configuration-packages",
        PlanFileName);

    private static string NormalizeReason(string? reason)
    {
        var value = (reason ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (value.Length > 500) throw new ArgumentException("Apply reason may not exceed 500 characters.", nameof(reason));
        return string.IsNullOrWhiteSpace(value) ? "Operator-requested signed configuration deployment." : value;
    }

    private static string ValidatePackageId(string packageId)
    {
        var value = (packageId ?? string.Empty).Trim();
        if (value.Length is < 1 or > 96 || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new ArgumentException("Package ID is invalid.", nameof(packageId));
        return value;
    }
}

public static class ConfigurationChangeSetBuilder
{
    private sealed record DomainSpec(string Name, string JsonProperty, string? IdProperty);

    private static readonly DomainSpec[] Domains =
    [
        new("Connections", "connections", "id"),
        new("Tags", "tags", "tagId"),
        new("Data routes", "dataRoutes", "id"),
        new("Sites", "sites", "id"),
        new("Assets", "assets", "id"),
        new("Devices", "devices", "id"),
        new("Asset templates", "assetTemplates", "id"),
        new("Layouts", "layouts", "id"),
        // ConfigurationSemanticNormalizer projects Published screens/templates into a
        // stable array with identities screen:<id> / template:<id>.
        new("SCADA engineering", "scadaEngineering", "id"),
        new("Alarm rules", "alarmRules", "id"),
        new("Runtime settings", "runtime", null),
    ];

    public static IReadOnlyList<ConfigurationDomainChange> Compare(string currentJson, string targetJson)
    {
        using var current = JsonDocument.Parse(currentJson);
        using var target = JsonDocument.Parse(targetJson);
        var result = new List<ConfigurationDomainChange>(Domains.Length);
        foreach (var domain in Domains)
        {
            if (!current.RootElement.TryGetProperty(domain.JsonProperty, out var currentElement)
                || !target.RootElement.TryGetProperty(domain.JsonProperty, out var targetElement))
            {
                result.Add(new ConfigurationDomainChange(domain.Name, 0, 0, 1, [], [], ["<domain>"]));
                continue;
            }

            result.Add(domain.IdProperty is null
                ? CompareObject(domain.Name, currentElement, targetElement)
                : CompareArray(domain.Name, domain.IdProperty, currentElement, targetElement));
        }
        return result;
    }

    public static string ComputeSemanticHash(string json)
    {
        using var document = JsonDocument.Parse(json);
        var canonical = new StringBuilder();
        foreach (var domain in Domains)
        {
            canonical.Append(domain.JsonProperty).Append('=');
            if (!document.RootElement.TryGetProperty(domain.JsonProperty, out var element))
            {
                canonical.Append("<missing>");
            }
            else if (domain.IdProperty is null)
            {
                canonical.Append(Canonicalize(element));
            }
            else
            {
                var indexed = Index(element, domain.IdProperty);
                foreach (var pair in indexed.OrderBy(x => x.Key, StringComparer.Ordinal))
                    canonical.Append(pair.Key).Append(':').Append(pair.Value).Append(';');
            }
            canonical.Append('\u001e');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();
    }

    private static ConfigurationDomainChange CompareObject(
        string name,
        JsonElement current,
        JsonElement target)
    {
        var changed = string.Equals(Canonicalize(current), Canonicalize(target), StringComparison.Ordinal)
            ? Array.Empty<string>()
            : ["<domain>"];
        return new ConfigurationDomainChange(name, 0, 0, changed.Length, [], [], changed);
    }

    private static ConfigurationDomainChange CompareArray(
        string name,
        string idProperty,
        JsonElement current,
        JsonElement target)
    {
        var currentItems = Index(current, idProperty);
        var targetItems = Index(target, idProperty);
        var added = targetItems.Keys.Except(currentItems.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var removed = currentItems.Keys.Except(targetItems.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var changed = currentItems.Keys.Intersect(targetItems.Keys, StringComparer.Ordinal)
            .Where(id => !string.Equals(currentItems[id], targetItems[id], StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        return new ConfigurationDomainChange(name, added.Count, removed.Count, changed.Count, added, removed, changed);
    }

    private static Dictionary<string, string> Index(JsonElement array, string idProperty)
    {
        if (array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Portable configuration domain is not an array.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            if (!item.TryGetProperty(idProperty, out var idElement) || idElement.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"Portable configuration item is missing '{idProperty}'.");
            var id = idElement.GetString();
            if (string.IsNullOrWhiteSpace(id) || !result.TryAdd(id, Canonicalize(item)))
                throw new InvalidDataException($"Portable configuration contains an invalid or duplicate '{idProperty}'.");
        }
        return result;
    }

    private static string Canonicalize(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonical(writer, element);
            writer.Flush();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: false);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                writer.WriteNullValue();
                break;
            default:
                throw new InvalidDataException($"Unsupported JSON value kind {element.ValueKind}.");
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConfigurationApplyPlan))]
[JsonSerializable(typeof(ConfigurationApplyPlanRequest))]
internal sealed partial class ConfigurationApplyJsonContext : JsonSerializerContext;
