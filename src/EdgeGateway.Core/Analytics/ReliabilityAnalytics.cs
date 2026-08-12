using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Analytics;

public sealed record MetricCoverage(int EligibleRecords, int UsedRecords, string? MissingReason)
{
    public decimal Ratio => EligibleRecords == 0 ? 0 : decimal.Divide(UsedRecords, EligibleRecords);
}
public sealed record ReliabilityMetric(string Name, double? Value, string Unit, MetricCoverage Coverage);
public sealed record ParetoItem(string Category, double DowntimeMinutes, int IncidentCount);
public sealed record ReliabilityReport(IReadOnlyList<ParetoItem> DowntimePareto, ReliabilityMetric Mttr,
    IReadOnlyDictionary<string, int> RootCauses);

public static class ReliabilityAnalytics
{
    public static ReliabilityReport Calculate(IEnumerable<Incident> source, DateTimeOffset from, DateTimeOffset to, int maximumRecords = 10_000)
    {
        if (to <= from) throw new ArgumentException("End must follow start.");
        if (maximumRecords is < 1 or > 100_000) throw new ArgumentOutOfRangeException(nameof(maximumRecords));
        var eligible = source.Where(i => i.CreatedAt >= from && i.CreatedAt < to).OrderBy(i => i.CreatedAt).Take(maximumRecords).ToList();
        var resolved = eligible.Where(i => i.ResolvedAt.HasValue && i.ResolvedAt >= i.CreatedAt).ToList();
        var pareto = resolved.Where(i => !string.IsNullOrWhiteSpace(i.DowntimeCategory))
            .GroupBy(i => i.DowntimeCategory!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ParetoItem(g.Key, g.Sum(i => (i.ResolvedAt!.Value - i.CreatedAt).TotalMinutes), g.Count()))
            .OrderByDescending(x => x.DowntimeMinutes).ThenBy(x => x.Category, StringComparer.Ordinal).ToList();
        double? mttr = resolved.Count == 0 ? null : resolved.Average(i => (i.ResolvedAt!.Value - i.CreatedAt).TotalMinutes);
        var causes = resolved.Where(i => !string.IsNullOrWhiteSpace(i.RootCause)).GroupBy(i => i.RootCause!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count());
        return new(pareto, new("MTTR", mttr, "minutes", new(eligible.Count, resolved.Count, resolved.Count == 0 ? "No resolved incidents in range." : null)), causes);
    }
}
