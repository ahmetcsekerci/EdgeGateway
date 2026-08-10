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

    /// <summary>Ağ geçidinin ayakta kalma süresi (ISO-8601 süre biçimi, örn. "01:23:45").</summary>
    public string Uptime { get; set; } = "00:00:00";

    /// <summary>Veri hattının saniyede işlediği değer sayısı (kayan pencere ortalaması).</summary>
    public double IngestRate { get; set; }

    // --- Süreç sağlığı (System Diagnostics) ---------------------------------
    // Kurumsal işletme (ops) görünürlüğü: barındıran süreç ne kadar CPU/RAM
    // tüketiyor, kaç canlı istemci bağlı. Rakip ürünlerde bu bilgi ayrı
    // araçlara gömülüdür; burada tek panoda açığa çıkarılır.

    /// <summary>Barındıran sürecin CPU kullanımı (%), tüm çekirdeklere göre normalize.</summary>
    public double CpuUsagePercent { get; set; }

    /// <summary>Süreç çalışma kümesi (working set) — fiziksel RAM kullanımı, bayt.</summary>
    public long WorkingSetBytes { get; set; }

    /// <summary>.NET yönetilen yığın (managed heap) boyutu, bayt (GC.GetTotalMemory).</summary>
    public long ManagedMemoryBytes { get; set; }

    /// <summary>Sürecin aktif iş parçacığı (thread) sayısı.</summary>
    public int ThreadCount { get; set; }

    /// <summary>Süreç başından beri gerçekleşen 2. nesil (Gen2) GC sayısı.</summary>
    public int Gen2Collections { get; set; }

    /// <summary>Şu anda bağlı canlı SignalR istemcisi (operatör istasyonu) sayısı.</summary>
    public int ActiveConnections { get; set; }

    /// <summary>Kayıtlı her protokol adaptörünün canlı sağlık durumu.</summary>
    public List<AdapterStatus> AdapterHealths { get; set; } = new();
}

/// <summary>
/// Tek bir protokol adaptörünün izleme görünümü. Yönetim panosundaki
/// "Adapter Health" tablosunu besler.
/// </summary>
public sealed class AdapterStatus
{
    /// <summary>Adaptörün benzersiz örnek adı (örn. "opcua-primary").</summary>
    public string InstanceName { get; set; } = string.Empty;

    /// <summary>Adaptör tipi (örn. "OpcUa", "MqttTest").</summary>
    public string AdapterType { get; set; } = string.Empty;

    /// <summary>Sağlık durumu: Stopped / Healthy / Degraded / Faulted.</summary>
    public string Health { get; set; } = "Stopped";

    /// <summary>Son başarılı okuma zaman damgası (UTC), hiç okunmadıysa null.</summary>
    public DateTime? LastSuccessfulRead { get; set; }

    /// <summary>Toplam başarılı okuma sayısı.</summary>
    public long SuccessfulReadCount { get; set; }

    /// <summary>Toplam başarısız okuma sayısı.</summary>
    public long FailedReadCount { get; set; }

    /// <summary>Bu adaptöre atanmış (abone olunan) etiket sayısı.</summary>
    public int SubscribedTags { get; set; }
}
