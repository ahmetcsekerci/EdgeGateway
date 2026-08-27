using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Deployment;

/// <summary>
/// Logical, portable site configuration. Operational state (historian values, alarm
/// events, work orders, users, sessions and migration evidence) is intentionally not
/// part of this document. Secrets are represented only by boolean requirements so a
/// package can be reviewed, stored and transported without leaking credentials.
/// </summary>
public sealed class PortableConfigurationDocument
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public DateTimeOffset ExportedAtUtc { get; set; }
    public string SourceGatewayId { get; set; } = string.Empty;
    public string SourceSiteId { get; set; } = string.Empty;
    public string? SiteProfile { get; set; }

    public List<AdapterInstanceRecord> Connections { get; set; } = [];
    public List<TagDefinition> Tags { get; set; } = [];
    public List<PortableDataRoute> DataRoutes { get; set; } = [];
    public List<Site> Sites { get; set; } = [];
    public List<IndustrialAsset> Assets { get; set; } = [];
    public List<IndustrialDevice> Devices { get; set; } = [];
    public List<AssetTemplate> AssetTemplates { get; set; } = [];
    public List<ScadaLayout> Layouts { get; set; } = [];
    public ScadaPackage ScadaEngineering { get; set; } = new();
    public List<ScadaAlarmRule> AlarmRules { get; set; } = [];
    public PortableRuntimeSettings Runtime { get; set; } = new();
}

/// <summary>
/// Northbound route configuration without the credential itself. Apply code must
/// preserve/provision credentials on the target and may never infer an empty password
/// is equivalent to the source credential.
/// </summary>
public sealed class PortableDataRoute
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DataRouteType Type { get; set; }
    public bool Enabled { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string? Username { get; set; }
    public bool RequiresPassword { get; set; }
    public bool UseTls { get; set; }
    public string? CaCertificatePath { get; set; }
    public string? ClientCertificatePath { get; set; }
    public bool RequiresClientCertificatePassword { get; set; }
    public string? TlsTargetHost { get; set; }
    public bool CheckCertificateRevocation { get; set; } = true;
    public int Qos { get; set; } = 1;
    public bool Retain { get; set; }
    public string TopicTemplate { get; set; } = "edgegateway/{tagId}";
    public string[] TagIds { get; set; } = [];
    public string[] DeviceIds { get; set; } = [];
    public string[] AssetIds { get; set; } = [];
    public string[] SemanticRoles { get; set; } = [];
    public Dictionary<string, string> Mappings { get; set; } = [];
    public int MaxBatchSize { get; set; } = 100;
    public int MaxBacklog { get; set; } = 10_000;
    public int RetrySeconds { get; set; } = 5;
    public int ConfigurationVersion { get; set; } = 1;

    public static PortableDataRoute FromRuntime(DataRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);
        return new PortableDataRoute
        {
            Id = route.Id,
            Name = route.Name,
            Type = route.Type,
            Enabled = route.Enabled,
            Destination = route.Destination,
            Username = route.Username,
            RequiresPassword = route.HasPassword || !string.IsNullOrEmpty(route.Password),
            UseTls = route.UseTls,
            CaCertificatePath = route.CaCertificatePath,
            ClientCertificatePath = route.ClientCertificatePath,
            RequiresClientCertificatePassword = route.HasClientCertificatePassword || !string.IsNullOrEmpty(route.ClientCertificatePassword),
            TlsTargetHost = route.TlsTargetHost,
            CheckCertificateRevocation = route.CheckCertificateRevocation,
            Qos = route.Qos,
            Retain = route.Retain,
            TopicTemplate = route.TopicTemplate,
            TagIds = [.. route.TagIds],
            DeviceIds = [.. route.DeviceIds],
            AssetIds = [.. route.AssetIds],
            SemanticRoles = [.. route.SemanticRoles],
            Mappings = route.Mappings.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal),
            MaxBatchSize = route.MaxBatchSize,
            MaxBacklog = route.MaxBacklog,
            RetrySeconds = route.RetrySeconds,
            ConfigurationVersion = route.ConfigurationVersion,
        };
    }

    public DataRoute ToRuntime(string? targetPassword, string? targetClientCertificatePassword = null)
    {
        return new DataRoute
        {
            Id = Id,
            Name = Name,
            Type = Type,
            Enabled = Enabled,
            Destination = Destination,
            Username = Username,
            Password = targetPassword,
            UseTls = UseTls,
            CaCertificatePath = CaCertificatePath,
            ClientCertificatePath = ClientCertificatePath,
            ClientCertificatePassword = targetClientCertificatePassword,
            TlsTargetHost = TlsTargetHost,
            CheckCertificateRevocation = CheckCertificateRevocation,
            Qos = Qos,
            Retain = Retain,
            TopicTemplate = TopicTemplate,
            TagIds = [.. TagIds],
            DeviceIds = [.. DeviceIds],
            AssetIds = [.. AssetIds],
            SemanticRoles = [.. SemanticRoles],
            Mappings = Mappings.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal),
            MaxBatchSize = MaxBatchSize,
            MaxBacklog = MaxBacklog,
            RetrySeconds = RetrySeconds,
            ConfigurationVersion = ConfigurationVersion,
        };
    }
}

/// <summary>
/// Portable subset of RuntimeConfig. Password material is deliberately absent; the
/// target either preserves an already provisioned secret or requires the operator to
/// provide one through the normal secret/configuration channel.
/// </summary>
public sealed class PortableRuntimeSettings
{
    public double Deadband { get; set; } = 0.5;
    public string MqttHost { get; set; } = "mosquitto";
    public int MqttPort { get; set; } = 1883;
    public string MqttTopic { get; set; } = "sensors/#";
    public string MqttClientId { get; set; } = string.Empty;
    public string MqttUsername { get; set; } = string.Empty;
    public bool RequiresMqttPassword { get; set; }
    public bool MqttUseTls { get; set; }
    public string MqttCaCertificatePath { get; set; } = string.Empty;
    public string MqttClientCertificatePath { get; set; } = string.Empty;
    public bool RequiresMqttClientCertificatePassword { get; set; }
    public string MqttTlsTargetHost { get; set; } = string.Empty;
    public bool MqttCheckCertificateRevocation { get; set; } = true;
    public string PurgeCheckInterval { get; set; } = "00:10:00";
    public string PurgeDiskPath { get; set; } = "/data";
    public int PurgeMaxAgeDays { get; set; } = 30;
    public string ModbusHost { get; set; } = "modbus-sim";
    public int ModbusPort { get; set; } = 5020;
    public int ModbusUnitId { get; set; } = 1;
    public int ModbusPollIntervalMs { get; set; } = 1000;
    public bool ModbusEnabled { get; set; } = true;
    public string OpcUaEndpoint { get; set; } = "opc.tcp://opc-plc:50000";
    public string OpcUaSecurityPolicy { get; set; } = "None";
    public string OpcUaAuthMode { get; set; } = "Anonymous";
    public bool EnableWorkOrderApproval { get; set; }
    public string ApprovalStructure { get; set; } = "RoleBased";
    public string ApprovalRoles { get; set; } = "supervisor,admin";
}

public sealed record PortableConfigurationCounts(
    int Connections,
    int Tags,
    int DataRoutes,
    int Sites,
    int Assets,
    int Devices,
    int AssetTemplates,
    int Layouts,
    int ScadaScreens,
    int ScadaTemplates,
    int AlarmRules);

public static class PortableConfigurationPolicy
{
    public static IReadOnlyList<string> Validate(PortableConfigurationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var errors = new List<string>();

        if (document.FormatVersion != PortableConfigurationDocument.CurrentFormatVersion)
            errors.Add($"Unsupported portable configuration format {document.FormatVersion}.");

        ValidateUnique(document.Connections.Select(x => x.Id), "connection", errors);
        ValidateUnique(document.Tags.Select(x => x.TagId), "tag", errors);
        ValidateUnique(document.DataRoutes.Select(x => x.Id), "data route", errors);
        ValidateUnique(document.Sites.Select(x => x.Id), "site", errors);
        ValidateUnique(document.Assets.Select(x => x.Id), "asset", errors);
        ValidateUnique(document.Devices.Select(x => x.Id), "device", errors);
        ValidateUnique(document.AssetTemplates.Select(x => x.Id), "asset template", errors);
        ValidateUnique(document.Layouts.Select(x => x.Id), "layout", errors);
        ValidateUnique(document.ScadaEngineering.Screens.Select(x => x.Id), "SCADA screen", errors);
        ValidateUnique(document.ScadaEngineering.Templates.Select(x => x.Id), "SCADA template", errors);
        ValidateUnique(document.AlarmRules.Select(x => x.Id), "alarm rule", errors);

        var tagIds = document.Tags.Select(x => x.TagId).ToHashSet(StringComparer.Ordinal);
        var connectionIds = document.Connections.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var siteIds = document.Sites.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var assetIds = document.Assets.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var deviceIds = document.Devices.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var templateIds = document.AssetTemplates.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var devicesById = document.Devices.ToDictionary(x => x.Id, StringComparer.Ordinal);

        foreach (var tag in document.Tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.AdapterInstance) && !connectionIds.Contains(tag.AdapterInstance))
                errors.Add($"Tag '{tag.TagId}' references missing connection '{tag.AdapterInstance}'.");
            if (!string.IsNullOrWhiteSpace(tag.DeviceId) && !deviceIds.Contains(tag.DeviceId))
                errors.Add($"Tag '{tag.TagId}' references missing device '{tag.DeviceId}'.");
            if (!string.IsNullOrWhiteSpace(tag.AssetId) && !assetIds.Contains(tag.AssetId))
                errors.Add($"Tag '{tag.TagId}' references missing asset '{tag.AssetId}'.");
            if (!string.IsNullOrWhiteSpace(tag.DeviceId)
                && devicesById.TryGetValue(tag.DeviceId, out var device)
                && !string.IsNullOrWhiteSpace(tag.AssetId)
                && !string.IsNullOrWhiteSpace(device.AssetId)
                && !string.Equals(tag.AssetId, device.AssetId, StringComparison.Ordinal))
                errors.Add($"Tag '{tag.TagId}' asset '{tag.AssetId}' conflicts with device '{tag.DeviceId}' asset '{device.AssetId}'.");
        }

        foreach (var asset in document.Assets)
        {
            if (!siteIds.Contains(asset.SiteId))
                errors.Add($"Asset '{asset.Id}' references missing site '{asset.SiteId}'.");
            if (string.Equals(asset.ParentId, asset.Id, StringComparison.Ordinal))
                errors.Add($"Asset '{asset.Id}' cannot be its own parent.");
            else if (!string.IsNullOrWhiteSpace(asset.ParentId) && !assetIds.Contains(asset.ParentId))
                errors.Add($"Asset '{asset.Id}' references missing parent asset '{asset.ParentId}'.");
            if (!string.IsNullOrWhiteSpace(asset.TemplateId) && !templateIds.Contains(asset.TemplateId))
                errors.Add($"Asset '{asset.Id}' references missing template '{asset.TemplateId}'.");
        }
        ValidateAssetCycles(document.Assets, errors);

        foreach (var device in document.Devices)
        {
            if (!string.IsNullOrWhiteSpace(device.AssetId) && !assetIds.Contains(device.AssetId))
                errors.Add($"Device '{device.Id}' references missing asset '{device.AssetId}'.");
            if (!string.IsNullOrWhiteSpace(device.AdapterInstanceId) && !connectionIds.Contains(device.AdapterInstanceId))
                errors.Add($"Device '{device.Id}' references missing connection '{device.AdapterInstanceId}'.");
        }

        foreach (var route in document.DataRoutes)
        {
            foreach (var tagId in route.TagIds.Where(x => !tagIds.Contains(x)))
                errors.Add($"Data route '{route.Id}' references missing tag '{tagId}'.");
            foreach (var deviceId in route.DeviceIds.Where(x => !deviceIds.Contains(x)))
                errors.Add($"Data route '{route.Id}' references missing device '{deviceId}'.");
            foreach (var assetId in route.AssetIds.Where(x => !assetIds.Contains(x)))
                errors.Add($"Data route '{route.Id}' references missing asset '{assetId}'.");
        }

        foreach (var rule in document.AlarmRules)
        {
            if (!string.IsNullOrWhiteSpace(rule.TagId) && !tagIds.Contains(rule.TagId))
                errors.Add($"Alarm rule '{rule.Id}' references missing tag '{rule.TagId}'.");
            if (!string.IsNullOrWhiteSpace(rule.AssetId) && !assetIds.Contains(rule.AssetId))
                errors.Add($"Alarm rule '{rule.Id}' references missing asset '{rule.AssetId}'.");
        }

        return errors;
    }

    public static PortableConfigurationCounts Count(PortableConfigurationDocument document) => new(
        document.Connections.Count,
        document.Tags.Count,
        document.DataRoutes.Count,
        document.Sites.Count,
        document.Assets.Count,
        document.Devices.Count,
        document.AssetTemplates.Count,
        document.Layouts.Count,
        document.ScadaEngineering.Screens.Count,
        document.ScadaEngineering.Templates.Count,
        document.AlarmRules.Count);

    private static void ValidateUnique(IEnumerable<string> values, string kind, List<string> errors)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"Portable {kind} identifier is required.");
                continue;
            }
            if (!seen.Add(value)) errors.Add($"Duplicate portable {kind} identifier '{value}'.");
        }
    }

    private static void ValidateAssetCycles(IReadOnlyList<IndustrialAsset> assets, List<string> errors)
    {
        var parentById = assets.ToDictionary(x => x.Id, x => x.ParentId, StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in assets)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            var current = asset.Id;
            while (parentById.TryGetValue(current, out var parent) && !string.IsNullOrWhiteSpace(parent))
            {
                if (!path.Add(current))
                {
                    if (reported.Add(asset.Id))
                        errors.Add($"Asset hierarchy contains a cycle involving '{asset.Id}'.");
                    break;
                }
                current = parent;
            }
        }
    }
}
