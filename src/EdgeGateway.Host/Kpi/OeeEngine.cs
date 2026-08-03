using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// OEE (Overall Equipment Effectiveness) hesaplama motoru.
/// SensorData tablosundaki OEE ile ilgili etiket değerlerini okuyarak
/// Availability × Performance × Quality hesaplar.
/// </summary>
public sealed class OeeEngine : IOeeEngine
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private OeeSnapshot? _lastSnapshot;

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

        // --- Availability: makine çalışma süresi / planlı üretim süresi ---
        // "machine_state" etiketinden çalışma süresi hesapla
        var availabilityResult = await connection.QuerySingleOrDefaultAsync<(double RunMinutes, double DowntimeMinutes)>(
            """
            SELECT
                COALESCE(SUM(CASE WHEN Value = 1 THEN 1.0 ELSE 0.0 END), 0) AS RunMinutes,
                COALESCE(SUM(CASE WHEN Value = 0 THEN 1.0 ELSE 0.0 END), 0) AS DowntimeMinutes
            FROM SensorData
            WHERE TagId IN ('machine_state', 'running_status')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        double runMinutes = availabilityResult.RunMinutes;
        double downtimeMinutes = availabilityResult.DowntimeMinutes;
        double plannedMinutes = runMinutes + downtimeMinutes;
        if (plannedMinutes <= 0) plannedMinutes = windowHours * 60;

        double availability = plannedMinutes > 0 ? (runMinutes / plannedMinutes) * 100.0 : 0;

        // --- Performance: (toplam parça × ideal çevrim süresi) / fiili çalışma süresi ---
        var productionResult = await connection.QuerySingleOrDefaultAsync<(int TotalParts, double AvgCycleSec)>(
            """
            SELECT
                COALESCE(CAST(MAX(CASE WHEN TagId = 'total_parts' OR TagId = 'parts_counter' THEN Value END) AS INTEGER), 0) AS TotalParts,
                COALESCE(AVG(CASE WHEN TagId = 'cycle_time_sec' THEN Value END), 60.0) AS AvgCycleSec
            FROM SensorData
            WHERE TagId IN ('total_parts', 'parts_counter', 'cycle_time_sec')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        int totalParts = productionResult.TotalParts;
        double idealCycleSec = productionResult.AvgCycleSec > 0 ? productionResult.AvgCycleSec : 60.0;

        double performance = 0;
        if (runMinutes > 0 && totalParts > 0)
        {
            double actualCycleTime = (runMinutes * 60.0) / totalParts;
            performance = (idealCycleSec / actualCycleTime) * 100.0;
            if (performance > 100) performance = 100;
        }

        // --- Quality: (iyi parça / toplam parça) ---
        int defectiveParts = await connection.QuerySingleOrDefaultAsync<int>(
            """
            SELECT COALESCE(CAST(MAX(CASE WHEN TagId = 'defective_parts' OR TagId = 'scrap_counter' THEN Value END) AS INTEGER), 0)
            FROM SensorData
            WHERE TagId IN ('defective_parts', 'scrap_counter')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        double quality = totalParts > 0 ? ((double)(totalParts - defectiveParts) / totalParts) * 100.0 : 100;
        if (quality < 0) quality = 0;

        // OEE = A × P × Q
        double oee = (availability / 100.0) * (performance / 100.0) * (quality / 100.0) * 100.0;

        // --- Downtime breakdown (duruş nedenlerine göre) ---
        var downtimeBreakdown = await GetDowntimeBreakdownAsync(windowHours, ct);

        var snapshot = new OeeSnapshot
        {
            OeePercent = Math.Round(oee, 2),
            AvailabilityPercent = Math.Round(availability, 2),
            PerformancePercent = Math.Round(performance, 2),
            QualityPercent = Math.Round(quality, 2),
            PlannedProductionMinutes = Math.Round(plannedMinutes, 1),
            ActualRunMinutes = Math.Round(runMinutes, 1),
            DowntimeMinutes = Math.Round(downtimeMinutes, 1),
            DowntimeBreakdown = downtimeBreakdown,
            TotalPartsProduced = totalParts,
            DefectiveParts = defectiveParts,
            IdealCycleTimeSeconds = Math.Round(idealCycleSec, 2),
            WindowStartUtc = DateTime.UtcNow.AddHours(-windowHours),
            WindowEndUtc = now,
            CalculatedAtUtc = now
        };

        _lastSnapshot = snapshot;
        return snapshot;
    }

    /// <inheritdoc />
    public async Task<Dictionary<string, double>> GetDowntimeBreakdownAsync(double windowHours = 24, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var windowStart = DateTime.UtcNow.AddHours(-windowHours).ToString("O");

        var rows = await connection.QueryAsync<(
            string Reason,
            double Minutes
        )>(
            """
            SELECT
                COALESCE(TagId, 'Unknown') AS Reason,
                COUNT(*) * 1.0 AS Minutes
            FROM SensorData
            WHERE TagId LIKE 'downtime_%'
              AND Timestamp >= @WindowStart
              AND Value = 1
            GROUP BY TagId
            ORDER BY Minutes DESC;
            """,
            new { WindowStart = windowStart });

        var breakdown = new Dictionary<string, double>();
        foreach (var row in rows)
        {
            // "downtime_maintenance" → "Maintenance" gibi okunabilir isim
            var readable = row.Reason.Replace("downtime_", "").Replace("_", " ");
            readable = char.ToUpper(readable[0]) + readable[1..];
            breakdown[readable] = row.Minutes;
        }

        return breakdown;
    }
}