using System.Data.Common;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// Calculates OEE inside a caller-owned database snapshot. Reporting uses this
/// contract so OEE, production, alarms, and charts all observe the same SQLite
/// transaction instead of a sequence of independently changing snapshots.
/// </summary>
public interface IOeeSnapshotProvider
{
    Task<OeeSnapshot> CalculateRangeAsync(
        DbConnection connection,
        DbTransaction transaction,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        bool includeDowntimeBreakdown,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Calculates several ranges after loading each configured signal series
    /// once. All results share the same tag selection and database snapshot.
    /// </summary>
    Task<IReadOnlyList<OeeSnapshot>> CalculateRangesAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyList<OeeSnapshotRequest> requests,
        CancellationToken cancellationToken = default);
}

public sealed record OeeSnapshotRequest(
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    bool IncludeDowntimeBreakdown = false);
