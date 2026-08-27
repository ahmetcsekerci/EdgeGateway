using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Builds, verifies and stages portable logical configuration packages. Export represents
/// active engineering intent only; physically retained retired identities are removed by
/// the retirement projection before signing.
/// </summary>
public sealed class ConfigurationPackageService(
    IAdapterInstanceRepository adapters,
    ITagRepository tags,
    IDataRouteRepository routes,
    IIndustrialAssetRepository assets,
    IScadaLayoutRepository layouts,
    IScadaEngineeringRepository scadaEngineering,
    IScadaAlarmRepository alarms,
    RuntimeConfig runtimeConfig,
    ConfigurationPackageTrustStore trustStore,
    ConfigurationRetirementStore retirementStore,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<ConfigurationPackageService> logger)
{
    private readonly SemaphoreSlim _stageLock = new(1, 1);

    public ConfigurationPackageTrustInfo TrustInfo() => trustStore.GetTrustInfo();

    public async Task<ConfigurationPackage> ExportAsync(
        ConfigurationPackageExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var identity = await ResolveIdentityAsync(cancellationToken);
        var document = await CaptureAsync(identity, request.SiteProfile, cancellationToken);
        var structuralErrors = PortableConfigurationPolicy.Validate(document);
        if (structuralErrors.Count > 0)
            throw new InvalidOperationException("Current configuration is not portable: " + string.Join(" ", structuralErrors));

        var json = JsonSerializer.Serialize(document, ConfigurationPackageJsonContext.Default.PortableConfigurationDocument);
        var target = new ConfigurationTarget(
            string.IsNullOrWhiteSpace(request.TargetGatewayId) ? identity.GatewayId : request.TargetGatewayId.Trim(),
            string.IsNullOrWhiteSpace(request.TargetSiteId) ? identity.SiteId : request.TargetSiteId.Trim(),
            string.IsNullOrWhiteSpace(request.MinimumSoftwareVersion)
                ? CurrentSoftwareVersion().ToString(2)
                : request.MinimumSoftwareVersion.Trim(),
            request.MinimumSchema ?? ReleaseCatalog.Current.SchemaVersion,
            request.MaximumSchema ?? ReleaseCatalog.Current.SchemaVersion);

        var packageId = string.IsNullOrWhiteSpace(request.PackageId)
            ? $"edgecfg-{timeProvider.GetUtcNow():yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..54]
            : ValidatePackageId(request.PackageId);
        var version = string.IsNullOrWhiteSpace(request.Version)
            ? timeProvider.GetUtcNow().ToString("yyyyMMddHHmmss")
            : request.Version.Trim();

        return ConfigurationPackageFactory.CreateSigned(
            packageId, version, target, json, trustStore, request.SiteProfile);
    }

    public async Task<ConfigurationPackagePreflightReport> PreflightAsync(
        ConfigurationPackage package,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        var identity = await ResolveIdentityAsync(cancellationToken);
        var envelope = ConfigurationPackagePolicy.Preflight(
            package,
            trustStore,
            identity.GatewayId,
            identity.SiteId,
            CurrentSoftwareVersion(),
            ReleaseCatalog.Current.SchemaVersion);

        var errors = envelope.Errors.ToList();
        var warnings = new List<string>();
        PortableConfigurationDocument? document = null;

        if (envelope.Accepted)
        {
            try
            {
                document = JsonSerializer.Deserialize(
                    package.ConfigurationJson,
                    ConfigurationPackageJsonContext.Default.PortableConfigurationDocument);
                if (document is null) errors.Add("Portable configuration payload is empty.");
            }
            catch (JsonException ex)
            {
                errors.Add($"Portable configuration JSON is invalid: {ex.Message}");
            }
        }

        if (document is not null)
        {
            errors.AddRange(PortableConfigurationPolicy.Validate(document));
            await ValidateSecretsAsync(document, errors, warnings, cancellationToken);
            await ValidateScadaPackageAsync(document, errors, warnings, cancellationToken);

            if (!string.Equals(document.SiteProfile, package.SiteProfile, StringComparison.Ordinal))
                warnings.Add("Envelope site profile differs from payload site profile.");
            if (document.ExportedAtUtc == default)
                warnings.Add("Portable payload has no export timestamp.");
        }

        return new ConfigurationPackagePreflightReport
        {
            Accepted = errors.Count == 0,
            PackageId = package.PackageId,
            PackageVersion = package.Version,
            TargetGatewayId = package.Target.GatewayId,
            TargetSiteId = package.Target.SiteId,
            CurrentGatewayId = identity.GatewayId,
            CurrentSiteId = identity.SiteId,
            Errors = errors,
            Warnings = warnings,
            Counts = document is null ? null : PortableConfigurationPolicy.Count(document),
            SourceGatewayId = document?.SourceGatewayId,
            SourceSiteId = document?.SourceSiteId,
            ExportedAtUtc = document?.ExportedAtUtc,
        };
    }

    public async Task<ConfigurationPackageStageResult> StageAsync(
        ConfigurationPackage package,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var preflight = await PreflightAsync(package, cancellationToken);
        if (!preflight.Accepted)
            return new ConfigurationPackageStageResult(false, package.PackageId, null, preflight);

        var safeId = ValidatePackageId(package.PackageId);
        var stagingDirectory = ResolveStagingDirectory();
        Directory.CreateDirectory(stagingDirectory);
        var destination = Path.Combine(stagingDirectory, safeId + ".edgecfg.json");
        var temp = destination + $".{Guid.NewGuid():N}.tmp";

        await _stageLock.WaitAsync(cancellationToken);
        try
        {
            var json = JsonSerializer.Serialize(package, ConfigurationPackageJsonContext.Default.ConfigurationPackage);
            await File.WriteAllTextAsync(temp, json, cancellationToken);
            File.Move(temp, destination, overwrite: true);
            await AppendAuditAsync(new ConfigurationDeploymentAudit(
                timeProvider.GetUtcNow(),
                package.PackageId,
                string.IsNullOrWhiteSpace(actor) ? "unknown" : actor,
                "Staged",
                $"Signed portable configuration staged after successful preflight. SHA256={package.ConfigurationSha256}."),
                cancellationToken);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            _stageLock.Release();
        }

        logger.LogInformation("Configuration package {PackageId} staged at {Path}", package.PackageId, destination);
        return new ConfigurationPackageStageResult(true, package.PackageId, Path.GetFileName(destination), preflight);
    }

    public async Task<IReadOnlyList<StagedConfigurationPackageInfo>> ListStagedAsync(
        CancellationToken cancellationToken = default)
    {
        var directory = ResolveStagingDirectory();
        if (!Directory.Exists(directory)) return [];

        var result = new List<StagedConfigurationPackageInfo>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.edgecfg.json").Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var json = await File.ReadAllTextAsync(path, cancellationToken);
                var package = JsonSerializer.Deserialize(json, ConfigurationPackageJsonContext.Default.ConfigurationPackage);
                if (package is null) continue;
                result.Add(new StagedConfigurationPackageInfo(
                    package.PackageId,
                    package.Version,
                    package.ConfigurationSha256,
                    package.Target.GatewayId,
                    package.Target.SiteId,
                    new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Ignoring unreadable staged configuration package {Path}", path);
            }
        }
        return result;
    }

    public IReadOnlyList<ConfigurationRetirementRecord> ListRetirements() => retirementStore.List();

    private async Task<PortableConfigurationDocument> CaptureAsync(
        ConfigurationPackageIdentity identity,
        string? siteProfile,
        CancellationToken cancellationToken)
    {
        var connectionsTask = adapters.GetAllAsync(cancellationToken);
        var tagsTask = tags.GetAllAsync(cancellationToken);
        var routesTask = routes.ListAsync(cancellationToken);
        var sitesTask = assets.ListSitesAsync(cancellationToken);
        var assetsTask = assets.ListAssetsAsync(ct: cancellationToken);
        var devicesTask = assets.ListDevicesAsync(ct: cancellationToken);
        var templatesTask = assets.ListTemplatesAsync(cancellationToken);
        var layoutsTask = layouts.GetAllAsync(ct: cancellationToken);
        var alarmsTask = alarms.GetRulesAsync(cancellationToken);
        var scadaTask = scadaEngineering.ExportAsync(cancellationToken);

        await Task.WhenAll(
            connectionsTask, tagsTask, routesTask, sitesTask, assetsTask,
            devicesTask, templatesTask, layoutsTask, alarmsTask, scadaTask);

        var document = new PortableConfigurationDocument
        {
            ExportedAtUtc = timeProvider.GetUtcNow(),
            SourceGatewayId = identity.GatewayId,
            SourceSiteId = identity.SiteId,
            SiteProfile = string.IsNullOrWhiteSpace(siteProfile) ? null : siteProfile.Trim(),
            Connections = connectionsTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Tags = tagsTask.Result.OrderBy(x => x.TagId, StringComparer.Ordinal).ToList(),
            DataRoutes = routesTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).Select(PortableDataRoute.FromRuntime).ToList(),
            Sites = sitesTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Assets = assetsTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Devices = devicesTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            AssetTemplates = templatesTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Layouts = layoutsTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            ScadaEngineering = SortScadaPackage(scadaTask.Result),
            AlarmRules = alarmsTask.Result.OrderBy(x => x.Id, StringComparer.Ordinal)
                .Select(ClearTransientSuppression).ToList(),
            Runtime = PortableRuntime(runtimeConfig),
        };
        return retirementStore.ActiveProjection(document);
    }

    private async Task ValidateSecretsAsync(
        PortableConfigurationDocument document,
        List<string> errors,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        foreach (var route in document.DataRoutes.Where(x => x.RequiresPassword))
        {
            var existing = await routes.GetAsync(route.Id, cancellationToken);
            if (!string.IsNullOrEmpty(existing?.Password))
            {
                warnings.Add($"Data route '{route.Id}' will preserve its target-side password during apply.");
                continue;
            }

            var message = $"Data route '{route.Id}' requires a password that is intentionally absent from the package.";
            if (route.Enabled) errors.Add(message + " Provision the target credential before apply.");
            else warnings.Add(message + " The route is disabled.");
        }

        foreach (var route in document.DataRoutes.Where(x => x.RequiresClientCertificatePassword))
        {
            var existing = await routes.GetAsync(route.Id, cancellationToken);
            if (!string.IsNullOrEmpty(existing?.ClientCertificatePassword))
            {
                warnings.Add($"Data route '{route.Id}' will preserve its target-side client certificate password during apply.");
                continue;
            }
            var message = $"Data route '{route.Id}' requires a client certificate password that is intentionally absent from the package.";
            if (route.Enabled) errors.Add(message + " Provision the target credential before apply.");
            else warnings.Add(message + " The route is disabled.");
        }

        if (document.Runtime.RequiresMqttPassword)
        {
            if (string.IsNullOrEmpty(runtimeConfig.MqttPassword))
                errors.Add("Portable runtime configuration requires an MQTT password that is not provisioned on this target.");
            else
                warnings.Add("Runtime MQTT password is intentionally excluded and must be preserved from target-side secret state.");
        }
        if (document.Runtime.RequiresMqttClientCertificatePassword)
        {
            if (string.IsNullOrEmpty(runtimeConfig.MqttClientCertificatePassword))
                errors.Add("Portable runtime configuration requires an MQTT client certificate password that is not provisioned on this target.");
            else
                warnings.Add("MQTT client certificate password is intentionally excluded and must be preserved from target-side secret state.");
        }
    }

    private async Task ValidateScadaPackageAsync(
        PortableConfigurationDocument document,
        List<string> errors,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var validation = await scadaEngineering.ImportAsync(
            document.ScadaEngineering,
            dryRun: true,
            ct: cancellationToken);

        foreach (var issue in validation.Issues)
        {
            var text = $"SCADA {issue.Code}: {issue.Message}";
            if (string.Equals(issue.Severity, "Error", StringComparison.OrdinalIgnoreCase)) errors.Add(text);
            else warnings.Add(text);
        }
    }

    private async Task<ConfigurationPackageIdentity> ResolveIdentityAsync(CancellationToken cancellationToken)
    {
        var gatewayId = configuration["Deployment:ConfigurationPackages:GatewayId"];
        if (string.IsNullOrWhiteSpace(gatewayId)) gatewayId = "edgegateway";

        var siteId = configuration["Deployment:ConfigurationPackages:SiteId"];
        if (string.IsNullOrWhiteSpace(siteId))
        {
            var retiredSites = retirementStore.RetiredIds(ConfigurationRetirementDomains.Sites);
            var configuredSites = (await assets.ListSitesAsync(cancellationToken))
                .Where(x => !retiredSites.Contains(x.Id))
                .ToList();
            siteId = configuredSites.Count == 1 ? configuredSites[0].Id : "default-site";
        }

        return new ConfigurationPackageIdentity(gatewayId.Trim(), siteId.Trim());
    }

    private string ResolveStagingDirectory()
    {
        var configured = configuration["Deployment:ConfigurationPackages:StagingDirectory"];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(ReleaseStateBootstrap.ResolveStateRoot(configuration), "configuration-packages", "staged")
            : Path.GetFullPath(configured);
    }

    private async Task AppendAuditAsync(
        ConfigurationDeploymentAudit audit,
        CancellationToken cancellationToken)
    {
        var directory = ResolveStagingDirectory();
        Directory.CreateDirectory(directory);
        var line = JsonSerializer.Serialize(
            audit,
            ConfigurationPackageJsonContext.Default.ConfigurationDeploymentAudit) + Environment.NewLine;
        await File.AppendAllTextAsync(
            Path.Combine(directory, "deployment-audit.ndjson"),
            line,
            cancellationToken);
    }

    private static Version CurrentSoftwareVersion() =>
        new(ReleaseCatalog.Current.ProductMajor, ReleaseCatalog.Current.ProductMinor);

    private static string ValidatePackageId(string packageId)
    {
        var value = packageId.Trim();
        if (value.Length is < 1 or > 96 ||
            value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
            throw new ArgumentException(
                "Package ID may contain only ASCII letters, digits, '.', '-' and '_' and must be at most 96 characters.",
                nameof(packageId));
        return value;
    }

    private static PortableRuntimeSettings PortableRuntime(RuntimeConfig config) => new()
    {
        Deadband = config.Deadband,
        MqttHost = config.MqttHost,
        MqttPort = config.MqttPort,
        MqttTopic = config.MqttTopic,
        MqttClientId = config.MqttClientId,
        MqttUsername = config.MqttUsername,
        RequiresMqttPassword = !string.IsNullOrEmpty(config.MqttPassword),
        MqttUseTls = config.MqttUseTls,
        MqttCaCertificatePath = config.MqttCaCertificatePath,
        MqttClientCertificatePath = config.MqttClientCertificatePath,
        RequiresMqttClientCertificatePassword = !string.IsNullOrEmpty(config.MqttClientCertificatePassword),
        MqttTlsTargetHost = config.MqttTlsTargetHost,
        MqttCheckCertificateRevocation = config.MqttCheckCertificateRevocation,
        PurgeCheckInterval = config.PurgeCheckInterval,
        PurgeDiskPath = config.PurgeDiskPath,
        PurgeMaxAgeDays = config.PurgeMaxAgeDays,
        ModbusHost = config.ModbusHost,
        ModbusPort = config.ModbusPort,
        ModbusUnitId = config.ModbusUnitId,
        ModbusPollIntervalMs = config.ModbusPollIntervalMs,
        ModbusEnabled = config.ModbusEnabled,
        OpcUaEndpoint = config.OpcUaEndpoint,
        OpcUaSecurityPolicy = config.OpcUaSecurityPolicy,
        OpcUaAuthMode = config.OpcUaAuthMode,
        EnableWorkOrderApproval = config.EnableWorkOrderApproval,
        ApprovalStructure = config.ApprovalStructure,
        ApprovalRoles = config.ApprovalRoles,
    };

    private static ScadaAlarmRule ClearTransientSuppression(ScadaAlarmRule source) => new()
    {
        Id = source.Id,
        TagId = source.TagId,
        Name = source.Name,
        Description = source.Description,
        Message = source.Message,
        AssetId = source.AssetId,
        SemanticRole = source.SemanticRole,
        Priority = source.Priority,
        AcknowledgementRequired = source.AcknowledgementRequired,
        Latched = source.Latched,
        ConfigurationVersion = source.ConfigurationVersion,
        ArchivedAt = source.ArchivedAt,
        Severity = source.Severity,
        AlarmType = source.AlarmType,
        ThresholdValue = source.ThresholdValue,
        Deadband = source.Deadband,
        DelayOnSeconds = source.DelayOnSeconds,
        DelayOffSeconds = source.DelayOffSeconds,
        IsEnabled = source.IsEnabled,
        NotifyEmail = source.NotifyEmail,
        AutoCreateWorkOrder = source.AutoCreateWorkOrder,
        SuppressUntil = null,
        SuppressReason = null,
        SuppressedBy = null,
        SuppressedAt = null,
        SuppressionSource = null,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
    };

    private static ScadaPackage SortScadaPackage(ScadaPackage package)
    {
        package.Screens = package.Screens.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        package.Revisions = package.Revisions.OrderBy(x => x.ScreenId, StringComparer.Ordinal)
            .ThenBy(x => x.Revision).ToList();
        package.Templates = package.Templates.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        package.TemplateRevisions = package.TemplateRevisions.OrderBy(x => x.TemplateId, StringComparer.Ordinal)
            .ThenBy(x => x.Revision).ToList();
        return package;
    }
}

public sealed class ConfigurationPackageExportRequest
{
    public string? PackageId { get; set; }
    public string? Version { get; set; }
    public string? TargetGatewayId { get; set; }
    public string? TargetSiteId { get; set; }
    public string? MinimumSoftwareVersion { get; set; }
    public int? MinimumSchema { get; set; }
    public int? MaximumSchema { get; set; }
    public string? SiteProfile { get; set; }
}

public sealed class ConfigurationPackagePreflightReport
{
    public bool Accepted { get; set; }
    public string PackageId { get; set; } = string.Empty;
    public string PackageVersion { get; set; } = string.Empty;
    public string TargetGatewayId { get; set; } = string.Empty;
    public string TargetSiteId { get; set; } = string.Empty;
    public string CurrentGatewayId { get; set; } = string.Empty;
    public string CurrentSiteId { get; set; } = string.Empty;
    public string? SourceGatewayId { get; set; }
    public string? SourceSiteId { get; set; }
    public DateTimeOffset? ExportedAtUtc { get; set; }
    public List<string> Errors { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public PortableConfigurationCounts? Counts { get; set; }
}

public sealed record ConfigurationPackageIdentity(string GatewayId, string SiteId);
public sealed record ConfigurationPackageStageResult(
    bool Staged,
    string PackageId,
    string? FileName,
    ConfigurationPackagePreflightReport Preflight);
public sealed record StagedConfigurationPackageInfo(
    string PackageId,
    string Version,
    string Sha256,
    string TargetGatewayId,
    string TargetSiteId,
    DateTimeOffset StagedAtUtc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PortableConfigurationDocument))]
[JsonSerializable(typeof(ConfigurationPackage))]
[JsonSerializable(typeof(ConfigurationDeploymentAudit))]
internal sealed partial class ConfigurationPackageJsonContext : JsonSerializerContext;
