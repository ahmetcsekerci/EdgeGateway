using EdgeGateway.Core.Analytics;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Tests;

public sealed class P22ReliabilityAnalyticsTests
{
    [Fact]
    public void Missing_data_produces_null_not_fabricated_metric()
    {
        var now = DateTimeOffset.UtcNow;
        var report = ReliabilityAnalytics.Calculate([], now.AddHours(-1), now);

        Assert.Null(report.Mttr.Value);
        Assert.Equal(0, report.Mttr.Coverage.Ratio);
        Assert.Equal(0, report.IncidentCount);
        Assert.Equal(0, report.DowntimeMinutes);
        Assert.Empty(report.Assets);
    }

    [Fact]
    public void Pareto_is_deterministic_and_reports_coverage()
    {
        var now = DateTimeOffset.UtcNow;
        var data = new[]
        {
            new Incident
            {
                Id = "resolved",
                AssetId = "pump-1",
                CreatedAt = now.AddMinutes(-20),
                ResolvedAt = now.AddMinutes(-10),
                State = IncidentState.Resolved,
                RootCause = "Bearing",
                DowntimeCategory = "Mechanical"
            },
            new Incident
            {
                Id = "open",
                AssetId = "pump-1",
                CreatedAt = now.AddMinutes(-8),
                State = IncidentState.Investigating
            }
        };

        var report = ReliabilityAnalytics.Calculate(data, now.AddHours(-1), now);

        Assert.Equal(10, report.DowntimePareto[0].DowntimeMinutes);
        Assert.Equal(2, report.Mttr.Coverage.EligibleRecords);
        Assert.Equal(1, report.Mttr.Coverage.UsedRecords);
        Assert.Equal(1, report.OpenIncidentCount);
        Assert.Equal("Attention", report.Assets.Single().Status);
        Assert.Equal(10, report.Assets.Single().MttrMinutes);
    }

    [Fact]
    public void Asset_without_valid_resolution_is_marked_insufficient_instead_of_getting_fake_mttr()
    {
        var now = DateTimeOffset.UtcNow;
        var report = ReliabilityAnalytics.Calculate(
            [new Incident { Id = "x", AssetId = "motor-7", CreatedAt = now.AddMinutes(-5), State = IncidentState.Resolved }],
            now.AddHours(-1),
            now);

        var asset = Assert.Single(report.Assets);
        Assert.Null(asset.MttrMinutes);
        Assert.Equal("InsufficientData", asset.Status);
        Assert.Equal(0, asset.MttrCoverage.Ratio);
    }
}
