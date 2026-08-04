using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Kpi;

public sealed class OeeEngine : IOeeEngine
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private volatile OeeSnapshot? _lastSnapshot;

    public OeeEngine(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public OeeSnapshot? LastSnapshot => _lastSnapshot;

    /// <inheritdoc />
    public async Task<OeeSnapshot> CalculateAsync(double windowHours = 8, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var windowStart = DateTime.UtcNow.AddHours(-windowHours).ToString("O");
        var now = DateTime.UtcNow;

        // --- Availability ---
        // DAP038: nullable tuple ensures zero-row detection for value-type returns.
        var availabilityResult = await connection.QuerySingleOrDefaultAsync<(double RunMinutes, double DowntimeMinutes)?>(
            """
            SELECT
                COALESCE(SUM(CASE WHEN Value = 1 THEN 1.0 ELSE 0.0 END), 0) AS RunMinutes,
                COALESCE(SUM(CASE WHEN Value = 0 THEN 1.0 ELSE 0.0 END), 0) AS DowntimeMinutes
            FROM SensorData
            WHERE TagId IN ('machine_state', 'running_status')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        var avail = availabilityResult ?? (RunMinutes: 0.0, DowntimeMinutes: 0.0);
        double runMinutes = avail.RunMinutes;
        double downtimeMinutes = avail.DowntimeMinutes;
        double plannedMinutes = runMinutes + downtimeMinutes;
        if (plannedMinutes <= 0) plannedMinutes = windowHours * 60;

        double availability = plannedMinutes > 0 ? (runMinutes / plannedMinutes) * 100.0 : 0;

        // --- Performance ---
        var productionResult = await connection.QuerySingleOrDefaultAsync<(int TotalParts, double AvgCycleSec)?>(
            """
            SELECT
                COALESCE(CAST(MAX(CASE WHEN TagId = 'total_parts' OR TagId = 'parts_counter' THEN Value END) AS INTEGER), 0) AS TotalParts,
                COALESCE(AVG(CASE WHEN TagId = 'cycle_time_sec' THEN Value END), 60.0) AS AvgCycleSec
            FROM SensorData
            WHERE TagId IN ('total_parts', 'parts_counter', 'cycle_time_sec')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        var prod = productionResult ?? (TotalParts: 0, AvgCycleSec: 60.0);
        int totalParts = prod.TotalParts;
        double idealCycleSec = prod.AvgCycleSec > 0 ? prod.AvgCycleSec : 60.0;

        double performance = 0;
        if (runMinutes > 0 && totalParts > 0)
        {
            double actualCycleTime = (runMinutes * 60.0) / totalParts;
            performance = (idealCycleSec / actualCycleTime) * 100.0;
            if (performance > 100) performance = 100;
        }

        // --- Quality ---
        double quality = 100;
        int defectiveParts = 0;

        var qualityResult = await connection.QuerySingleOrDefaultAsync<(int GoodParts, int TotalParts)?>(
            """
            SELECT
                COALESCE(CAST(MAX(CASE WHEN TagId IN ('good_parts', 'pass_count') THEN Value END) AS INTEGER), 0) AS GoodParts,
                COALESCE(CAST(MAX(CASE WHEN TagId IN ('total_parts', 'parts_counter') THEN Value END) AS INTEGER), 0) AS TotalParts
            FROM SensorData
            WHERE TagId IN ('good_parts', 'pass_count', 'total_parts', 'parts_counter')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        if (qualityResult.HasValue && qualityResult.Value.TotalParts > 0)
        {
            defectiveParts = qualityResult.Value.TotalParts - qualityResult.Value.GoodParts;
            quality = (qualityResult.Value.GoodParts / (double)qualityResult.Value.TotalParts) * 100.0;
        }

        double oee = (availability * performance * quality) / 10000.0;

        var snapshot = new OeeSnapshot
        {
            OeePercent = Math.Round(oee, 1),
            AvailabilityPercent = Math.Round(availability, 1),
            PerformancePercent = Math.Round(performance, 1),
            QualityPercent = Math.Round(quality, 1),
            PlannedProductionMinutes = Math.Round(plannedMinutes, 1),
            ActualRunMinutes = Math.Round(runMinutes, 1),
            DowntimeMinutes = Math.Round(downtimeMinutes, 1),
            TotalPartsProduced = totalParts,
            DefectiveParts = defectiveParts,
            IdealCycleTimeSeconds = Math.Round(idealCycleSec, 2),
            WindowStartUtc = DateTime.UtcNow.AddHours(-windowHours),
            WindowEndUtc = now,
            CalculatedAtUtc = DateTime.UtcNow,
        };

        _lastSnapshot = snapshot;
        return snapshot;
    }

    /// <inheritdoc />
    public async Task<Dictionary<string, double>> GetDowntimeBreakdownAsync(double windowHours = 24, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var windowStart = DateTime.UtcNow.AddHours(-windowHours).ToString("O");

        var rows = await connection.QueryAsync<(string Reason, double Minutes)>(
            """
            SELECT
                COALESCE(dt.Reason, 'Unknown') AS Reason,
                COALESCE(SUM(CASE WHEN sd.Value = 0 THEN 1.0 ELSE 0.0 END), 0) AS Minutes
            FROM SensorData sd
            LEFT JOIN DowntimeReasons dt ON sd.TagId = dt.TagId
            WHERE sd.TagId IN ('machine_state', 'running_status')
              AND sd.Value = 0
              AND sd.Timestamp >= @WindowStart
            GROUP BY dt.Reason;
            """,
            new { WindowStart = windowStart });

        var result = new Dictionary<string, double>();
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(row.Reason))
                result[row.Reason] = Math.Round(row.Minutes, 1);
        }

        return result;
    }
}