using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Deterministic commissioning assessment for one adapter instance. The result is
/// intentionally evidence-based: configuration alone is never enough to report a
/// commissioned device; runtime health, tag bindings and fresh telemetry must also
/// be present.
/// </summary>
public static class CommissioningAssessment
{
    public static CommissioningReport Create(
        AdapterInstanceRecord record,
        AdapterInstanceStatus? status,
        IReadOnlyCollection<TagDefinition> boundTags,
        IReadOnlyCollection<TagValue> liveValues,
        DateTimeOffset now)
    {
        var freshWindow = TimeSpan.FromMilliseconds(Math.Max(15_000L, record.PollingIntervalMs * 5L));
        var tagIds = boundTags.Select(t => t.TagId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var freshValues = liveValues
            .Where(v => tagIds.Contains(v.TagId) && now - v.GatewayTimestamp <= freshWindow)
            .GroupBy(v => v.TagId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(v => v.GatewayTimestamp).First())
            .ToList();

        var goodFresh = freshValues.Count(v => v.Quality == Quality.Good);
        var checks = new List<CommissioningCheck>
        {
            Check("configuration", "Configuration enabled", record.Enabled,
                record.Enabled ? "Adapter is enabled." : "Adapter is disabled."),
            Check("runtime", "Runtime connection healthy", string.Equals(status?.Health, "Healthy", StringComparison.OrdinalIgnoreCase),
                status is null ? "Runtime instance is not registered." : $"Runtime health: {status.Health}."),
            Check("bindings", "Tags bound to device", boundTags.Count > 0,
                boundTags.Count > 0 ? $"{boundTags.Count} enabled tag(s) are bound." : "No enabled tags are bound to this adapter."),
            Check("telemetry", "Fresh telemetry received", goodFresh > 0,
                goodFresh > 0
                    ? $"{goodFresh}/{boundTags.Count} bound tag(s) have fresh Good-quality telemetry."
                    : $"No Good-quality telemetry received within {freshWindow.TotalSeconds:0}s."),
        };

        var passed = checks.Count(c => c.Passed);
        return new CommissioningReport
        {
            InstanceId = record.Id,
            GeneratedAt = now,
            Ready = passed == checks.Count,
            ScorePercent = (int)Math.Round(passed * 100d / checks.Count),
            BoundTagCount = boundTags.Count,
            FreshTagCount = goodFresh,
            LastSuccessfulRead = status?.LastSuccessfulRead,
            Checks = checks,
        };
    }

    private static CommissioningCheck Check(string id, string label, bool passed, string detail) =>
        new() { Id = id, Label = label, Passed = passed, Detail = detail };
}

public sealed class CommissioningReport
{
    public string InstanceId { get; set; } = string.Empty;
    public DateTimeOffset GeneratedAt { get; set; }
    public bool Ready { get; set; }
    public int ScorePercent { get; set; }
    public int BoundTagCount { get; set; }
    public int FreshTagCount { get; set; }
    public DateTimeOffset? LastSuccessfulRead { get; set; }
    public List<CommissioningCheck> Checks { get; set; } = new();
}

public sealed class CommissioningCheck
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public string Detail { get; set; } = string.Empty;
}
