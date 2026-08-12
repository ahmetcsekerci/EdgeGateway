using EdgeGateway.Core.Models;
using EdgeGateway.Host.Scada;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P5HistorianAnalyticsTests
{
    [Fact]
    public void Planner_AutoResolution_RemainsBounded()
    {
        var plan = HistorianAnalytics.Plan(
            DateTimeOffset.Parse("2026-01-01T00:00:00Z"),
            DateTimeOffset.Parse("2026-07-01T00:00:00Z"));

        Assert.InRange(plan.EstimatedBuckets, 1, HistorianAnalytics.MaxBuckets);
        Assert.True(plan.BucketSeconds >= 3600);
    }

    [Fact]
    public void Aggregation_ExcludesBadValues_FromEngineeringStatistics_ButPreservesQualityCounts()
    {
        var from = DateTimeOffset.Parse("2026-08-12T00:00:00Z");
        var rows = new[]
        {
            Record(from.AddSeconds(1), 10, Quality.Good),
            Record(from.AddSeconds(2), 20, Quality.Uncertain),
            Record(from.AddSeconds(3), 9999, Quality.Bad),
        };

        var bucket = Assert.Single(HistorianAnalytics.Aggregate(rows, from, from.AddMinutes(1), 60));

        Assert.Equal(3, bucket.TotalCount);
        Assert.Equal(1, bucket.GoodCount);
        Assert.Equal(1, bucket.UncertainCount);
        Assert.Equal(1, bucket.BadCount);
        Assert.Equal(Quality.Bad, bucket.Quality);
        Assert.Equal(10, bucket.Min);
        Assert.Equal(20, bucket.Max);
        Assert.Equal(15, bucket.Avg);
        Assert.Equal(10, bucket.First);
        Assert.Equal(20, bucket.Last);
    }

    [Fact]
    public void AllBadBucket_HasNoSyntheticStatistics()
    {
        var from = DateTimeOffset.Parse("2026-08-12T00:00:00Z");
        var bucket = Assert.Single(HistorianAnalytics.Aggregate(
            [Record(from.AddSeconds(1), 1, Quality.Bad)], from, from.AddMinutes(1), 60));

        Assert.Null(bucket.Min);
        Assert.Null(bucket.Max);
        Assert.Null(bucket.Avg);
        Assert.Null(bucket.First);
        Assert.Null(bucket.Last);
    }

    [Fact]
    public void InvalidRange_IsRejected()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<ArgumentOutOfRangeException>(() => HistorianAnalytics.Plan(now, now));
    }

    private static SensorRecord Record(DateTimeOffset timestamp, double value, Quality quality) => new()
    {
        TagId = "tag-1", Timestamp = timestamp, Value = value, Quality = quality, CreatedAt = timestamp
    };
}
