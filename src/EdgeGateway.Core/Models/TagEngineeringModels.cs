namespace EdgeGateway.Core.Models;

public sealed class ScanClass
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Normal";
    public int? IntervalMs { get; set; } = 1000;
    public int TimeoutMs { get; set; } = 1000;
    public int Priority { get; set; } = 50;
    public bool Enabled { get; set; } = true;
    public bool EventDriven { get; set; }
    public string Description { get; set; } = "";
}

public sealed class HistorianPolicy
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Always";
    public string Mode { get; set; } = "Always";
    public bool Enabled { get; set; } = true;
    public double? DeadbandOverride { get; set; }
    public int? MinimumIntervalMs { get; set; }
    public string QualityAcceptance { get; set; } = "GoodOnly";
    public string Description { get; set; } = "";
}

public enum TagChangeKind { Create, Update, Unchanged, Conflict, Invalid }
public sealed record TagFieldDiff(string Field, string? Previous, string? Next);
public sealed class TagChangeItem
{
    public int Row { get; set; }
    public TagChangeKind Kind { get; set; }
    public TagDefinition Proposed { get; set; } = new();
    public List<TagFieldDiff> Differences { get; set; } = [];
    public List<string> Errors { get; set; } = [];
}
public sealed class TagChangePlan
{
    public string BatchId { get; set; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "manual";
    public string Fingerprint { get; set; } = "";
    public List<TagChangeItem> Items { get; set; } = [];
    public bool CanApply => Items.Count > 0 && Items.All(x => x.Kind is TagChangeKind.Create or TagChangeKind.Update or TagChangeKind.Unchanged);
}
public sealed class TagBulkPatch
{
    public List<long> Ids { get; set; } = [];
    public bool? Enabled { get; set; }
    public string? AssetId { get; set; }
    public string? DeviceId { get; set; }
    public string? ScanClassId { get; set; }
    public string? HistorianPolicyId { get; set; }
    public string? Unit { get; set; }
    public double? Deadband { get; set; }
    public string? SemanticRole { get; set; }
    public string? Reason { get; set; }
}
public sealed class TagEngineeringApplyRequest
{
    public TagChangePlan Plan { get; set; } = new();
    public string Reason { get; set; } = "";
}
public sealed record TagDependency(string Type, string Id, string Description, bool Blocking);
public sealed class TagImpactAnalysis { public string TagId { get; set; } = ""; public List<TagDependency> Dependencies { get; set; } = []; }
public sealed class TemplateInstantiationRequest
{
    public string AssetId { get; set; } = "";
    public string TemplateId { get; set; } = "";
    public string? DeviceId { get; set; }
    public string? ConnectionId { get; set; }
    public string Protocol { get; set; } = "";
    public Dictionary<string,string> AddressBindings { get; set; } = [];
}
public sealed class TagPage
{
    public List<TagDefinition> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int Total { get; set; }
}
