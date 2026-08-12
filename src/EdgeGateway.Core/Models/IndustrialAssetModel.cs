namespace EdgeGateway.Core.Models;

public sealed class Site
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string TimeZone { get; set; } = "UTC";
    public string Location { get; set; } = "";
    public string Metadata { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class IndustrialAsset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string SiteId { get; set; } = "";
    public string? ParentId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string AssetType { get; set; } = "Equipment";
    public string Criticality { get; set; } = "Normal";
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public string PhysicalLocation { get; set; } = "";
    public DateTimeOffset? CommissionedAt { get; set; }
    public string? TemplateId { get; set; }
    public string Metadata { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string Path { get; set; } = "";
}

public sealed class IndustrialDevice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? AssetId { get; set; }
    public string? AdapterInstanceId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Protocol { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public string FirmwareVersion { get; set; } = "";
    public string EndpointIdentity { get; set; } = "";
    public string Metadata { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AssetTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string AssetType { get; set; } = "";
    public string Metadata { get; set; } = "{}";
    public List<AssetTemplateRole> Roles { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AssetTemplateRole
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TemplateId { get; set; } = "";
    public string SemanticRole { get; set; } = "";
    public bool Required { get; set; }
    public string Description { get; set; } = "";
    public string Direction { get; set; } = "Read";
    public string EngineeringUnit { get; set; } = "";
    public string DataType { get; set; } = "";
}

public sealed class AssetTemplateValidation
{
    public string Status { get; set; } = "Complete";
    public List<string> MissingRequiredRoles { get; set; } = [];
}

public sealed class AssetLiveTag
{
    public long Id { get; set; }
    public string TagId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public string? SemanticRole { get; set; }
    public string? DeviceId { get; set; }
    public double? Value { get; set; }
    public int? Quality { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
}

public sealed class AssetOperationalDetail
{
    public IndustrialAsset Asset { get; set; } = new();
    public List<IndustrialDevice> Devices { get; set; } = [];
    public List<AssetLiveTag> LiveData { get; set; } = [];
    public List<AlarmInstance> Alarms { get; set; } = [];
    public List<string> ScadaAlarmEventIds { get; set; } = [];
    public List<string> WorkOrderIds { get; set; } = [];
    public List<string> AdapterInstanceIds { get; set; } = [];
    public AssetTemplateValidation TemplateValidation { get; set; } = new();
}
