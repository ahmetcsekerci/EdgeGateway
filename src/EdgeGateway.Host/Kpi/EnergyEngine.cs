using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Kpi;

public sealed class EnergyEngine : IEnergyEngine
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private volatile EnergySnapshot? _lastSnapshot;

    public EnergyEngine(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public EnergySnapshot? LastSnapshot => _lastSnapshot;

    /// <inheritdoc />
    [DapperAot]
    [BindTupleByName]
    public async Task<EnergySnapshot> CalculateAsync(double windowHours = 24, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var windowStart = DateTime.UtcNow.AddHours(-windowHours).ToString("O");
        var now = DateTime.UtcNow;

        // DAP038: nullable tuple ensures zero-row detection for value-type returns.
        var energyResult = await connection.QuerySingleOrDefaultAsync<(
            double AvgPowerKw,
            double PeakPowerKw,
            double MeterReadingTotal
        )?>(
            """
            SELECT
                COALESCE(AVG(CASE WHEN TagId = 'power_kw' THEN Value END), 0) AS AvgPowerKw,
                COALESCE(MAX(CASE WHEN TagId = 'power_kw' THEN Value END), 0) AS PeakPowerKw,
                COALESCE(MAX(CASE WHEN TagId IN ('energy_total_kwh', 'meter_reading') THEN Value END), 0) AS MeterReadingTotal
            FROM SensorData
            WHERE TagId IN ('power_kw', 'energy_total_kwh', 'meter_reading')
              AND Timestamp >= @WindowStart;
            """,
            new { WindowStart = windowStart });

        var e = energyResult ?? (AvgPowerKw: 0.0, PeakPowerKw: 0.0, MeterReadingTotal: 0.0);

        var totalKwh = e.AvgPowerKw * windowHours;
        // assume cost per kWh is configurable — hardcoded default 0.15
        const double costPerKwh = 0.15;

        var snapshot = new EnergySnapshot
        {
            TotalEnergyKwh = Math.Round(totalKwh, 2),
            InstantPowerKw = Math.Round(e.AvgPowerKw, 2),
            PeakPowerKw = Math.Round(e.PeakPowerKw, 2),
            AveragePowerKw = Math.Round(e.AvgPowerKw, 2),
            EstimatedDailyCost = Math.Round(totalKwh / windowHours * 24 * costPerKwh, 2),
            EstimatedMonthlyCost = Math.Round(totalKwh / windowHours * 720 * costPerKwh, 2),
            CostPerKwh = costPerKwh,
            MeterReadingTotal = Math.Round(e.MeterReadingTotal, 2),
            WindowStartUtc = DateTime.UtcNow.AddHours(-windowHours),
            WindowEndUtc = now,
            CalculatedAtUtc = DateTime.UtcNow,
        };

        _lastSnapshot = snapshot;
        return snapshot;
    }
}
