using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Tests;

public sealed class P20ShadowParityTests
{
    [Fact]
    public void Matching_fresh_values_pass_cutover_gate()
    {
        var now = DateTimeOffset.UtcNow;
        var project = new MigrationProject { Id = "m1", RequiredCoveragePercent = 100, RequiredParityPercent = 99.5 };
        var mappings = new[]
        {
            new ShadowTagMapping { Id = "a", ProjectId = "m1", LegacyTag = "OLD.PV", EdgeTagId = "NEW_PV", AbsoluteTolerance = 0.2, RelativeTolerancePercent = 0, MaxAgeSeconds = 10 }
        };
        var refs = new Dictionary<string, ShadowReferenceSample>(StringComparer.OrdinalIgnoreCase)
        {
            ["OLD.PV"] = new() { ProjectId = "m1", LegacyTag = "OLD.PV", Value = 50.0, Timestamp = now.AddSeconds(-1), Quality = "Good" }
        };
        var edge = new Dictionary<string, TagSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            ["NEW_PV"] = new() { TagId = "NEW_PV", Value = 50.1, Timestamp = now, Quality = Quality.Good }
        };

        var report = ShadowParityEvaluator.Evaluate(project, mappings, refs, edge, now);
        Assert.True(report.MeetsCutoverGate);
        Assert.Equal(100, report.CoveragePercent);
        Assert.Equal(100, report.ParityPercent);
        Assert.Equal(ShadowParityStatus.Passing, report.Items[0].Status);
    }

    [Fact]
    public void Missing_stale_and_diverged_values_cannot_hide_behind_parity_percentage()
    {
        var now = DateTimeOffset.UtcNow;
        var project = new MigrationProject { Id = "m1", RequiredCoveragePercent = 100, RequiredParityPercent = 90 };
        var mappings = new[]
        {
            Map("1", "LEGACY.1", "EDGE_1"),
            Map("2", "LEGACY.2", "EDGE_2"),
            Map("3", "LEGACY.3", "EDGE_3")
        };
        var refs = new Dictionary<string, ShadowReferenceSample>(StringComparer.OrdinalIgnoreCase)
        {
            ["LEGACY.1"] = Ref("LEGACY.1", 10, now),
            ["LEGACY.2"] = Ref("LEGACY.2", 10, now),
            ["LEGACY.3"] = Ref("LEGACY.3", 10, now.AddMinutes(-1))
        };
        var edge = new Dictionary<string, TagSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            ["EDGE_1"] = Edge("EDGE_1", 10, now),
            ["EDGE_2"] = Edge("EDGE_2", 20, now),
            ["EDGE_3"] = Edge("EDGE_3", 10, now)
        };

        var report = ShadowParityEvaluator.Evaluate(project, mappings, refs, edge, now);
        Assert.False(report.MeetsCutoverGate);
        Assert.Equal(2, report.ComparableCount);
        Assert.Equal(1, report.PassingCount);
        Assert.Equal(1, report.DivergedCount);
        Assert.Equal(66.667, report.CoveragePercent);
        Assert.Equal(50, report.ParityPercent);
        Assert.Contains(report.Items, x => x.Status == ShadowParityStatus.StaleReference);
    }

    [Fact]
    public void Relative_tolerance_scales_with_reference_value_but_absolute_tolerance_is_floor()
    {
        var now = DateTimeOffset.UtcNow;
        var project = new MigrationProject { Id = "m" };
        var mapping = new ShadowTagMapping
        {
            Id = "map", ProjectId = "m", LegacyTag = "L", EdgeTagId = "E",
            AbsoluteTolerance = 0.1, RelativeTolerancePercent = 1.0, MaxAgeSeconds = 5
        };
        var report = ShadowParityEvaluator.Evaluate(
            project,
            new[] { mapping },
            new Dictionary<string, ShadowReferenceSample>(StringComparer.OrdinalIgnoreCase) { ["L"] = Ref("L", 100, now) },
            new Dictionary<string, TagSnapshot>(StringComparer.OrdinalIgnoreCase) { ["E"] = Edge("E", 100.9, now) },
            now);
        Assert.Equal(ShadowParityStatus.Passing, report.Items[0].Status);
        Assert.Equal(1.0, report.Items[0].AllowedError, 6);
    }

    private static ShadowTagMapping Map(string id, string legacy, string edge) =>
        new() { Id = id, ProjectId = "m1", LegacyTag = legacy, EdgeTagId = edge, AbsoluteTolerance = 0.1, RelativeTolerancePercent = 0, MaxAgeSeconds = 10 };

    private static ShadowReferenceSample Ref(string tag, double value, DateTimeOffset at) =>
        new() { ProjectId = "m1", LegacyTag = tag, Value = value, Timestamp = at, Quality = "Good" };

    private static TagSnapshot Edge(string tag, double value, DateTimeOffset at) =>
        new() { TagId = tag, Value = value, Timestamp = at, Quality = Quality.Good };
}
