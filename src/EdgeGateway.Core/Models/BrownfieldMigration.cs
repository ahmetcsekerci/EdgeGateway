namespace EdgeGateway.Core.Models;

public enum MigrationProjectState
{
    Draft,
    Shadow,
    ReadyForReview,
    Approved,
    Archived
}

public enum ShadowParityStatus
{
    Passing,
    Diverged,
    MissingReference,
    MissingEdgeValue,
    StaleReference,
    StaleEdgeValue,
    BadEdgeQuality
}

/// <summary>
/// A brownfield migration project represents one controlled legacy-SCADA replacement scope.
/// The source system continues operating while EdgeGateway observes the same process in shadow mode.
/// </summary>
public sealed class MigrationProject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string SourceSystem { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public MigrationProjectState State { get; set; } = MigrationProjectState.Draft;
    public double RequiredParityPercent { get; set; } = 99.5;
    public double RequiredCoveragePercent { get; set; } = 100.0;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Maps one legacy supervisory point to one canonical EdgeGateway tag.</summary>
public sealed class ShadowTagMapping
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProjectId { get; set; } = string.Empty;
    public string LegacyTag { get; set; } = string.Empty;
    public string EdgeTagId { get; set; } = string.Empty;
    public double AbsoluteTolerance { get; set; } = 0.01;
    public double RelativeTolerancePercent { get; set; } = 0.1;
    public int MaxAgeSeconds { get; set; } = 10;
    public bool Enabled { get; set; } = true;
    public string EngineeringUnit { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Observation exported by the incumbent SCADA/OPC-DA bridge/temporary collector.
/// Phase 2 deliberately accepts a generic reference feed so validation is not tied to one legacy vendor.
/// </summary>
public sealed class ShadowReferenceSample
{
    public string ProjectId { get; set; } = string.Empty;
    public string LegacyTag { get; set; } = string.Empty;
    public double Value { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string Quality { get; set; } = "Good";
}

public sealed class ShadowParityItem
{
    public string MappingId { get; set; } = string.Empty;
    public string LegacyTag { get; set; } = string.Empty;
    public string EdgeTagId { get; set; } = string.Empty;
    public string EngineeringUnit { get; set; } = string.Empty;
    public ShadowParityStatus Status { get; set; }
    public double? ReferenceValue { get; set; }
    public double? EdgeValue { get; set; }
    public DateTimeOffset? ReferenceTimestamp { get; set; }
    public DateTimeOffset? EdgeTimestamp { get; set; }
    public double? AbsoluteError { get; set; }
    public double? RelativeErrorPercent { get; set; }
    public double AllowedError { get; set; }
    public string? Detail { get; set; }
}

public sealed class ShadowParityReport
{
    public string ProjectId { get; set; } = string.Empty;
    public DateTimeOffset GeneratedAt { get; set; }
    public int MappingCount { get; set; }
    public int ComparableCount { get; set; }
    public int PassingCount { get; set; }
    public int DivergedCount { get; set; }
    public double CoveragePercent { get; set; }
    public double ParityPercent { get; set; }
    public bool MeetsCutoverGate { get; set; }
    public double RequiredCoveragePercent { get; set; }
    public double RequiredParityPercent { get; set; }
    public List<ShadowParityItem> Items { get; set; } = [];
}

/// <summary>Pure deterministic parity evaluation used by runtime and qualification tests.</summary>
public static class ShadowParityEvaluator
{
    public static ShadowParityReport Evaluate(
        MigrationProject project,
        IReadOnlyList<ShadowTagMapping> mappings,
        IReadOnlyDictionary<string, ShadowReferenceSample> references,
        IReadOnlyDictionary<string, TagSnapshot> edgeSnapshots,
        DateTimeOffset now)
    {
        var items = new List<ShadowParityItem>();
        foreach (var mapping in mappings.Where(x => x.Enabled))
        {
            references.TryGetValue(mapping.LegacyTag, out var reference);
            edgeSnapshots.TryGetValue(mapping.EdgeTagId, out var edge);
            items.Add(EvaluateItem(mapping, reference, edge, now));
        }

        var comparable = items.Count(x => x.Status is ShadowParityStatus.Passing or ShadowParityStatus.Diverged);
        var passing = items.Count(x => x.Status == ShadowParityStatus.Passing);
        var total = items.Count;
        var coverage = total == 0 ? 0 : comparable * 100.0 / total;
        var parity = comparable == 0 ? 0 : passing * 100.0 / comparable;

        return new ShadowParityReport
        {
            ProjectId = project.Id,
            GeneratedAt = now,
            MappingCount = total,
            ComparableCount = comparable,
            PassingCount = passing,
            DivergedCount = items.Count(x => x.Status == ShadowParityStatus.Diverged),
            CoveragePercent = Math.Round(coverage, 3),
            ParityPercent = Math.Round(parity, 3),
            RequiredCoveragePercent = project.RequiredCoveragePercent,
            RequiredParityPercent = project.RequiredParityPercent,
            MeetsCutoverGate = total > 0 && coverage >= project.RequiredCoveragePercent && parity >= project.RequiredParityPercent,
            Items = items
        };
    }

    private static ShadowParityItem EvaluateItem(
        ShadowTagMapping mapping,
        ShadowReferenceSample? reference,
        TagSnapshot? edge,
        DateTimeOffset now)
    {
        var item = new ShadowParityItem
        {
            MappingId = mapping.Id,
            LegacyTag = mapping.LegacyTag,
            EdgeTagId = mapping.EdgeTagId,
            EngineeringUnit = mapping.EngineeringUnit,
            ReferenceValue = reference?.Value,
            ReferenceTimestamp = reference?.Timestamp,
            EdgeValue = edge?.Value,
            EdgeTimestamp = edge?.Timestamp,
        };

        if (reference is null)
            return Fail(item, ShadowParityStatus.MissingReference, "No legacy/reference sample has been received.");
        if (edge is null || !edge.Value.HasValue || !edge.Timestamp.HasValue)
            return Fail(item, ShadowParityStatus.MissingEdgeValue, "No current EdgeGateway value is available.");
        if (now - reference.Timestamp > TimeSpan.FromSeconds(mapping.MaxAgeSeconds))
            return Fail(item, ShadowParityStatus.StaleReference, "Legacy/reference sample is stale.");
        if (now - edge.Timestamp.Value > TimeSpan.FromSeconds(mapping.MaxAgeSeconds))
            return Fail(item, ShadowParityStatus.StaleEdgeValue, "EdgeGateway sample is stale.");
        if (!string.Equals(reference.Quality, "Good", StringComparison.OrdinalIgnoreCase))
            return Fail(item, ShadowParityStatus.MissingReference, $"Reference quality is {reference.Quality}.");
        if (edge.Quality != Quality.Good)
            return Fail(item, ShadowParityStatus.BadEdgeQuality, $"EdgeGateway quality is {edge.Quality}.");

        var delta = Math.Abs(edge.Value.Value - reference.Value);
        var relativeBase = Math.Abs(reference.Value);
        var relativeAllowance = relativeBase * Math.Max(0, mapping.RelativeTolerancePercent) / 100.0;
        var allowance = Math.Max(Math.Max(0, mapping.AbsoluteTolerance), relativeAllowance);
        item.AbsoluteError = delta;
        item.RelativeErrorPercent = relativeBase <= double.Epsilon
            ? (delta <= double.Epsilon ? 0 : null)
            : delta * 100.0 / relativeBase;
        item.AllowedError = allowance;
        item.Status = delta <= allowance ? ShadowParityStatus.Passing : ShadowParityStatus.Diverged;
        item.Detail = item.Status == ShadowParityStatus.Passing
            ? "Reference and EdgeGateway values are within tolerance."
            : $"Absolute error {delta:G6} exceeds allowed error {allowance:G6}.";
        return item;
    }

    private static ShadowParityItem Fail(ShadowParityItem item, ShadowParityStatus status, string detail)
    {
        item.Status = status;
        item.Detail = detail;
        return item;
    }
}
