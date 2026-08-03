namespace EdgeGateway.Core.Models;

/// <summary>
/// Ağ geçidinin genel durum özeti. Yönetici (izleme) ekranının
/// Genel Bakış sayfasını besleyen veri modelidir.
/// </summary>
public sealed class GatewayStatus
{
    /// <summary>SQLite veritabanındaki toplam kayıt sayısı.</summary>
    public long SensorDataCount { get; set; }

    /// <summary>Yapılandırılmış etiket (tag) sayısı.</summary>
    public long ConfiguredTags { get; set; }

    /// <summary>Şu anda izlenen etkin etiket sayısı.</summary>
    public long EnabledTags { get; set; }

    /// <summary>Veri hattı kanalındaki bekleyen (tamponlanan) mesaj sayısı.</summary>
    public long PendingChannelItems { get; set; }

    /// <summary>Veri hattı kanalının toplam kapasitesi.</summary>
    public long ChannelCapacity { get; set; }

    /// <summary>Belirtilen disk yolunun doluluk yüzdesi.</summary>
    public double DiskUsagePercent { get; set; }

    /// <summary>Son purge/temizleme çalışmasının ne zaman yapıldığı.</summary>
    public DateTimeOffset? LastPurgeRun { get; set; }

    /// <summary>Son purge sırasında silinen satır sayısı.</summary>
    public long LastPurgeDeletedRows { get; set; }

    /// <summary>Son purge uygulanan kuralın açıklaması.</summary>
    public string LastPurgeRule { get; set; } = string.Empty;

    /// <summary>Son senkronizasyon denemesinin ne zaman yapıldığı.</summary>
    public DateTimeOffset? LastSyncAttempt { get; set; }

    /// <summary>Son senkronizasyonun başarılı olup olmadığı.</summary>
    public bool LastSyncSuccess { get; set; }
}
