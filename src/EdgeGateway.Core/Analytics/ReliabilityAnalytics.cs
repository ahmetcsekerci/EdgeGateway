using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Analytics;

public sealed record MetricCoverage(int EligibleRecords, int UsedRecords, string? MissingReason)
{
    public decimal Ratio => EligibleRecords == 0 ? 0 : decimal.Divide(UsedRecords, EligibleRecords);
}

public sealed record ReliabilityMetric(string Name, double? Value, string Unit, MetricCoverage Coverage);
public sealed record ParetoItem(string Category, double DowntimeMinutes, int IncidentCount);
public sealed record AssetReliabilityItem(
    string AssetId,
    int IncidentCount,
    int OpenIncidentCount,
    int ResolvedIncidentCount,
    double DowntimeMinutes,
    double? MttrMinutes,
    DateTimeOffset? LatestIncidentAt,
    string Status,
    MetricCoverage MttrCoverage);

public sealed record ReliabilityReport(
    DateTimeOffset From,
    DateTimeOffset To,
    int IncidentCount,
    int OpenIncidentCount,
    int ResolvedIncidentCount,
    double DowntimeMinutes,
    ReliabilityMetric Mttr,
    IReadOnlyList<ParetoItem> DowntimePareto,
    IReadOnlyDictionary<string, int> RootCauses,
    IReadOnlyList<AssetReliabilityItem> Assets);

/// <summary>
/// Deterministic reliability analytics derived only from persisted incidents. No
/// availability, MTBF or predictive metric is fabricated when the source data cannot
/// support it. Resolution time is used as downtime only for incidents that have a
/// valid ResolvedAt timestamp.
/// </summary>
public static class ReliabilityAnalytics
{
    public static ReliabilityReport Calculate(
        IEnumerable<Incident> source,
        DateTimeOffset from,
        DateTimeOffset to,
        int maximumRecords = 10_000)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (to <= from) throw new ArgumentException("End must follow start.");
        if (maximumRecords is < 1 or > 100_000) throw new ArgumentOutOfRangeException(nameof(maximumRecords));

        var eligible = source
            .Where(i => i.CreatedAt >= from && i.CreatedAt < to)
            .OrderBy(i => i.CreatedAt)
            .ThenBy(i => i.Id, StringComparer.Ordinal)
            .Take(maximumRecords)
            .ToList();

        var resolved = eligible
            .Where(i => i.ResolvedAt.HasValue && i.ResolvedAt >= i.CreatedAt)
            .ToList();

        static double DurationMinutes(Incident incident) =>
            (incident.ResolvedAt!.Value - incident.CreatedAt).TotalMinutes;

        var downtimeMinutes = resolved.Sum(DurationMinutes);
        var pareto = resolved
            .Where(i => !string.IsNullOrWhiteSpace(i.DowntimeCategory))
            .GroupBy(i => i.DowntimeCategory!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ParetoItem(g.Key, g.Sum(DurationMinutes), g.Count()))
            .OrderByDescending(x => x.DowntimeMinutes)
            .ThenBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
            .ToList();

        double? mttr = resolved.Count == 0 ? null : resolved.Average(DurationMinutes);
        var causes = resolved
            .Where(i => !string.IsNullOrWhiteSpace(i.RootCause))
            .GroupBy(i => i.RootCause!.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var assetRows = eligible
            .Where(i => !string.IsNullOrWhiteSpace(i.AssetId))
            .GroupBy(i => i.AssetId!.Trim(), StringComparer.Ordinal)
            .Select(group =>
            {
                var incidents = group.ToList();
                var assetResolved = incidents
                    .Where(i => i.ResolvedAt.HasValue && i.ResolvedAt >= i.CreatedAt)
                    .ToList();
                var open = incidents.Count(i => i.State is not IncidentState.Resolved and not IncidentState.Closed);
                var assetMttr = assetResolved.Count == 0 ? (double?)null : assetResolved.Average(DurationMinutes);
                var status = open > 0
                    ? "Attention"
                    : assetResolved.Count > 0
                        ? "Stable"
                        : "InsufficientData";

                return new AssetReliabilityItem(
                    group.Key,
                    incidents.Count,
                    open,
                    assetResolved.Count,
                    assetResolved.Sum(DurationMinutes),
                    assetMttr,
                    incidents.Max(i => (DateTimeOffset?)i.CreatedAt),
                    status,
                    new MetricCoverage(
                        incidents.Count,
                        assetResolved.Count,
                        assetResolved.Count == 0 ? "No resolved incidents for this asset in range." : null));
            })
            .OrderByDescending(x => x.OpenIncidentCount)
            .ThenByDescending(x => x.DowntimeMinutes)
            .ThenBy(x => x.AssetId, StringComparer.Ordinal)
            .ToList();

        var openCount = eligible.Count(i => i.State is not IncidentState.Resolved and not IncidentState.Closed);
        return new ReliabilityReport(
            from,
            to,
            eligible.Count,
            openCount,
            resolved.Count,
            downtimeMinutes,
            new ReliabilityMetric(
                "MTTR",
                mttr,
                "minutes",
                new MetricCoverage(
                    eligible.Count,
                    resolved.Count,
                    resolved.Count == 0 ? "No resolved incidents in range." : null)),
            pareto,
            causes,
            assetRows);
    }
}
