using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Kpi;

/// <summary>
/// Enerji tüketimi hesaplama motoru.
/// SensorData tablosundan enerji etiketlerini okuyarak kWh, tepe güç ve maliyet hesaplar.
/// </summary>
public sealed class EnergyEngine : IEnergyEngine
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private EnergySnapshot? _lastSnapshot;

    public EnergyEngine(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public EnergySnapshot? LastSnapshot => _lastSnapshot;

    /// <inheritdoc />
    public async Task<EnergySnapshot> CalculateAsync(double windowHours = 24, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var windowStart = DateTime.UtcNow.AddHours(-windowHours).ToString("O");
        var now = DateTime.UtcNow;

        // Enerji etiketleri: 'power_kw' (anlık güç), 'energy_total_kwh' (toplam sayaç okuması)
        var energyResult = await connection.QuerySingleOrDefaultAsync<(
            double AvgPowerKw,
            double PeakPowerKw,
            double MeterReadingTotal
        )>(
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

        double avgPower = energyResult.AvgPowerKw;
        double peakPower = energyResult.PeakPowerKw;
        double meterReading = energyResult.MeterReadingTotal;

        // Toplam enerji: ortalama güç × pencere süresi
        double totalEnergyKwh = avgPower * windowHours;

        // Anlık güç: son 1 dakikadaki ortalama güç
        var instantPower = await connection.QuerySingleOrDefaultAsync<double?>(
            """
            SELECT Value
            FROM SensorData
            WHERE TagId = 'power_kw'
              AND Timestamp >= @OneMinAgo
            ORDER BY Id DESC
            LIMIT 1;
            """,
            new { OneMinAgo = DateTime.UtcNow.AddMinutes(-1).ToString("O") });

        double instantPowerKw = instantPower ?? avgPower;

        // Maliyet hesaplama (varsayılan: 0.15 EUR/kWh, ayarlanabilir)
        double costPerKwh = 0.15;
        double estimatedDailyCost = totalEnergyKwh * costPerKwh;
        double estimatedMonthlyCost = estimatedDailyCost * 30;

        var snapshot = new EnergySnapshot
        {
            TotalEnergyKwh = Math.Round(totalEnergyKwh, 3),
            InstantPowerKw = Math.Round(instantPowerKw, 2),
            PeakPowerKw = Math.Round(peakPower, 2),
            AveragePowerKw = Math.Round(avgPower, 2),
            EstimatedDailyCost = Math.Round(estimatedDailyCost, 2),
            EstimatedMonthlyCost = Math.Round(estimatedMonthlyCost, 2),
            CostPerKwh = costPerKwh,
            MeterReadingTotal = Math.Round(meterReading, 3),
            WindowStartUtc = DateTime.UtcNow.AddHours(-windowHours),
            WindowEndUtc = now,
            CalculatedAtUtc = now
        };

        _lastSnapshot = snapshot;
        return snapshot;
    }
}