namespace EdgeGateway.Host;

/// <summary>
/// Süreç düzeyinde çalışma zamanı bilgileri (açılış anı vb.).
/// /api/monitoring/status uç noktası ayakta kalma süresini buradan hesaplar.
/// </summary>
public static class GatewayRuntime
{
    /// <summary>Ağ geçidi sürecinin başladığı an (UTC).</summary>
    public static DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    /// <summary>Açılıştan bu yana geçen süre.</summary>
    public static TimeSpan Uptime => DateTimeOffset.UtcNow - StartedAt;
}
