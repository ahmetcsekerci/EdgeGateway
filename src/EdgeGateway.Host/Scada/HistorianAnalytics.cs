using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Production-safe historian query planning and quality-aware downsampling primitives.
/// Keeps long-range trend queries bounded and prevents Bad-quality samples from silently
/// contaminating engineering aggregates.
/// </summary>
public static class HistorianAnalytics
{
    public const int MaxBuckets = 2000;

    public static HistorianQueryPlan Plan(DateTimeOffset from, DateTimeOffset to, int requestedBucketSeconds = 0)
    {
        if (from >= to) throw new ArgumentOutOfRangeException(nameof(from), "Historian range must be positive.");
        var totalSeconds = Math.Max(1, (to - from).TotalSeconds);
        var bucket = requestedBucketSeconds > 0
            ? requestedBucketSeconds
            : NiceBucketSeconds((int)Math.Ceiling(totalSeconds / 800d));

        bucket = Math.Max(1, bucket);
        if (Math.Ceiling(totalSeconds / bucket) > MaxBuckets)
            bucket = NiceBucketSeconds((int)Math.Ceiling(totalSeconds / MaxBuckets));

        return new HistorianQueryPlan(from.ToUniversalTime(), to.ToUniversalTime(), bucket,
            (int)Math.Ceiling(totalSeconds / bucket));
    }

    public static IReadOnlyList<HistorianBucket> Aggregate(
        IReadOnlyList<SensorRecord> records, DateTimeOffset from, DateTimeOffset to, int bucketSeconds)
    {
        var plan = Plan(from, to, bucketSeconds);
        return records
            .Where(r => r.Timestamp >= plan.From && r.Timestamp <= plan.To)
            .GroupBy(r => BucketStart(r.Timestamp, plan.BucketSeconds))
            .OrderBy(g => g.Key)
            .Select(g => BuildBucket(g.Key, g))
            .ToList();
    }

    private static HistorianBucket BuildBucket(DateTimeOffset start, IEnumerable<SensorRecord> source)
    {
        var rows = source.OrderBy(r => r.Timestamp).ToArray();
        var usable = rows.Where(r => r.Quality != Quality.Bad && double.IsFinite(r.Value)).ToArray();
        var worstQuality = rows.Any(r => r.Quality == Quality.Bad) ? Quality.Bad
            : rows.Any(r => r.Quality == Quality.Uncertain) ? Quality.Uncertain : Quality.Good;

        return new HistorianBucket
        {
            BucketStart = start,
            TotalCount = rows.LongLength,
            GoodCount = rows.LongCount(r => r.Quality == Quality.Good),
            UncertainCount = rows.LongCount(r => r.Quality == Quality.Uncertain),
            BadCount = rows.LongCount(r => r.Quality == Quality.Bad),
            Quality = worstQuality,
            First = usable.Length == 0 ? null : usable[0].Value,
            Last = usable.Length == 0 ? null : usable[^1].Value,
            Min = usable.Length == 0 ? null : usable.Min(r => r.Value),
            Max = usable.Length == 0 ? null : usable.Max(r => r.Value),
            Avg = usable.Length == 0 ? null : usable.Average(r => r.Value),
        };
    }

    private static DateTimeOffset BucketStart(DateTimeOffset timestamp, int bucketSeconds)
    {
        var unix = timestamp.ToUniversalTime().ToUnixTimeSeconds();
        return DateTimeOffset.FromUnixTimeSeconds(unix - (unix % bucketSeconds));
    }

    private static int NiceBucketSeconds(int seconds)
    {
        int[] choices = [1, 5, 10, 30, 60, 300, 900, 1800, 3600, 21600, 43200, 86400, 604800];
        foreach (var choice in choices)
            if (choice >= seconds) return choice;
        return choices[^1];
    }
}

public sealed record HistorianQueryPlan(DateTimeOffset From, DateTimeOffset To, int BucketSeconds, int EstimatedBuckets);

public sealed class HistorianBucket
{
    public DateTimeOffset BucketStart { get; set; }
    public long TotalCount { get; set; }
    public long GoodCount { get; set; }
    public long UncertainCount { get; set; }
    public long BadCount { get; set; }
    public Quality Quality { get; set; }
    public double? First { get; set; }
    public double? Last { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public double? Avg { get; set; }
}
