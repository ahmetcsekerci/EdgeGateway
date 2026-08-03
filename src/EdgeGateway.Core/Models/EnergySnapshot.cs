namespace EdgeGateway.Core.Models;

/// <summary>
/// Enerji tüketimi ve maliyet hesaplama sonucu.
/// </summary>
public sealed class EnergySnapshot
{
    /// <summary>Toplam enerji tüketimi (kWh)</summary>
    public double TotalEnergyKwh { get; set; }

    /// <summary>Anlık güç (kW)</summary>
    public double InstantPowerKw { get; set; }

    /// <summary>Pencere içindeki tepe güç (kW)</summary>
    public double PeakPowerKw { get; set; }

    /// <summary>Ortalama güç (kW)</summary>
    public double AveragePowerKw { get; set; }

    /// <summary>Tahmini günlük maliyet (yerel para birimi)</summary>
    public double EstimatedDailyCost { get; set; }

    /// <summary>Tahmini aylık maliyet</summary>
    public double EstimatedMonthlyCost { get; set; }

    /// <summary>kWh başına birim fiyat</summary>
    public double CostPerKwh { get; set; }

    /// <summary>Toplam aktif enerji sayacı okuması</summary>
    public double MeterReadingTotal { get; set; }

    /// <summary>Hesaplama penceresi başlangıcı (UTC)</summary>
    public DateTime WindowStartUtc { get; set; }

    /// <summary>Hesaplama penceresi sonu (UTC)</summary>
    public DateTime WindowEndUtc { get; set; }

    /// <summary>Son hesaplama zamanı (UTC)</summary>
    public DateTime CalculatedAtUtc { get; set; }
}