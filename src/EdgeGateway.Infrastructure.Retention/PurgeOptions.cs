namespace EdgeGateway.Infrastructure.Retention;

/// <summary>
/// Veri saklama ve acil temizleme (purge) motorunun yapılandırma seçenekleri.
/// </summary>
public sealed class PurgeOptions
{
    /// <summary>appsettings.json içindeki yapılandırma bölümünün adı.</summary>
    public const string SectionName = "Purge";

    /// <summary>Periyodik temizleme kontrol aralığı. Varsayılan: 1 saat.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Doluluk oranı izlenecek disk yolu.</summary>
    public string DiskPath { get; set; } = "/data";

    /// <summary>Normal koşullarda (düşük disk basıncı) korunacak maksimum veri yaşı (gün). Varsayılan: 30.</summary>
    public int MaxAgeDays { get; set; } = 30;

    /// <summary>
    /// Denetim/olay tablolarında (<c>tag_write_logs</c>, <c>alarm_events</c>)
    /// korunacak maksimum yaş (gün). Disk basıncından bağımsız, yaş temelli
    /// uygulanır. Aktif alarmlar yaşına bakılmaksızın korunur. Varsayılan: 90.
    /// </summary>
    public int AuditMaxAgeDays { get; set; } = 90;
}
