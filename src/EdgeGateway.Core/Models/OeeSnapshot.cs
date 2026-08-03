namespace EdgeGateway.Core.Models;

/// <summary>
/// OEE (Overall Equipment Effectiveness) hesaplama sonucu.
/// Availability × Performance × Quality = OEE %
/// </summary>
public sealed class OeeSnapshot
{
    /// <summary>Toplam OEE yüzdesi (0–100)</summary>
    public double OeePercent { get; set; }

    /// <summary>Uygunluk (Availability) yüzdesi (0–100)</summary>
    public double AvailabilityPercent { get; set; }

    /// <summary>Performans yüzdesi (0–100)</summary>
    public double PerformancePercent { get; set; }

    /// <summary>Kalite yüzdesi (0–100)</summary>
    public double QualityPercent { get; set; }

    /// <summary>Toplam planlı üretim süresi (dakika)</summary>
    public double PlannedProductionMinutes { get; set; }

    /// <summary>Fiili çalışma süresi (dakika)</summary>
    public double ActualRunMinutes { get; set; }

    /// <summary>Duruş süresi (dakika)</summary>
    public double DowntimeMinutes { get; set; }

    /// <summary>Duruş kırılımı (neden → dakika)</summary>
    public Dictionary<string, double> DowntimeBreakdown { get; set; } = new();

    /// <summary>Toplam üretilen parça sayısı</summary>
    public int TotalPartsProduced { get; set; }

    /// <summary>Kusurlu parça sayısı</summary>
    public int DefectiveParts { get; set; }

    /// <summary>İdeal çevrim süresi (saniye)</summary>
    public double IdealCycleTimeSeconds { get; set; }

    /// <summary>Hesaplama penceresi başlangıcı (UTC)</summary>
    public DateTime WindowStartUtc { get; set; }

    /// <summary>Hesaplama penceresi sonu (UTC)</summary>
    public DateTime WindowEndUtc { get; set; }

    /// <summary>Son hesaplama zamanı (UTC)</summary>
    public DateTime CalculatedAtUtc { get; set; }
}