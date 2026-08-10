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

    /// <summary>
    /// Makine durumunun güvenilir biçimde bilindiği ve OEE uygunluk
    /// paydasına katılan planlı üretim süresi (dakika).
    /// </summary>
    public double EvaluatedProductionMinutes { get; set; }

    /// <summary>Makine-durum telemetrisinin bilinmediği planlı süre (dakika)</summary>
    public double UnknownStateMinutes { get; set; }

    /// <summary>Planlı pencerenin güvenilir makine-durum verisiyle kapsanan yüzdesi</summary>
    public double DataCoveragePercent { get; set; }

    /// <summary>Bilinen makine durumunda ölçülen gerçek duruş süresi (dakika)</summary>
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

    /// <summary>
    /// Hesaplamada kullanılan üretim/kalite sinyallerinden biri eksik olduğunda
    /// kullanıcıya gösterilecek veri kalitesi uyarıları.
    /// </summary>
    public List<string> DataWarnings { get; set; } = new();
}

/// <summary>Tek bir vardiyanın karşılaştırmalı OEE özeti.</summary>
public sealed class OeeShiftSnapshot
{
    public string ShiftName { get; set; } = string.Empty;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public double OeePercent { get; set; }
    public double AvailabilityPercent { get; set; }
    public double PerformancePercent { get; set; }
    public double QualityPercent { get; set; }
    public double PlannedProductionMinutes { get; set; }
    public double EvaluatedProductionMinutes { get; set; }
    public double UnknownStateMinutes { get; set; }
    public double DataCoveragePercent { get; set; }
    public int TotalPartsProduced { get; set; }
    public int DefectiveParts { get; set; }
    public double DowntimeMinutes { get; set; }
}

/// <summary>Duruş Pareto grafiğinde kullanılan neden bazlı satır.</summary>
public sealed class DowntimeParetoItem
{
    public string Reason { get; set; } = string.Empty;
    public double Minutes { get; set; }
    public double Percentage { get; set; }
}

/// <summary>Özel OEE ekranının tek çağrıda aldığı birleşik veri modeli.</summary>
public sealed class OeeDashboardSnapshot
{
    public OeeSnapshot Current { get; set; } = new();
    public List<DowntimeParetoItem> DowntimePareto { get; set; } = new();
    public List<OeeShiftSnapshot> Shifts { get; set; } = new();
    public bool UsesConfiguredShiftSchedule { get; set; }
    public string SiteTimeZone { get; set; } = "UTC";
}
