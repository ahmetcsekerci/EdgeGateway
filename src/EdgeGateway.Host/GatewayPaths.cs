namespace EdgeGateway.Host;

/// <summary>
/// Ağ geçidinin kalıcı veri kökünü çözer.
///
/// Konteynerde <c>/data</c> (edge-data birimi) kullanılır; ancak yol
/// <c>EDGE_DATA_PATH</c> ortam değişkeniyle değiştirilebilir. Bu, konteyner
/// dışında (yerel geliştirme, systemd servisi, Raspberry Pi'de farklı bir
/// bağlama noktası) çalıştırmayı mümkün kılar — daha önce yollar koda
/// gömülüydü ve konteyner dışında çalıştırma başarısız oluyordu.
/// </summary>
public static class GatewayPaths
{
    /// <summary>Kalıcı veri kök dizini (varsayılan: /data).</summary>
    public static string DataRoot { get; } = ResolveDataRoot();

    /// <summary>Serilog dosya günlüklerinin yazılacağı dizin.</summary>
    public static string LogsDirectory => Path.Combine(DataRoot, "logs");

    /// <summary>OPC UA sertifika depolarının kök dizini.</summary>
    public static string CertificatesDirectory => Path.Combine(DataRoot, "certificates");

    /// <summary>Çalışma zamanı yapılandırma dosyasının varsayılan yolu.</summary>
    public static string DefaultConfigFile => Path.Combine(DataRoot, "config.json");

    /// <summary>Veritabanı yedeklerinin tutulduğu dizin.</summary>
    public static string BackupsDirectory => Path.Combine(DataRoot, "backups");

    private static string ResolveDataRoot()
    {
        var configured = Environment.GetEnvironmentVariable("EDGE_DATA_PATH");
        return string.IsNullOrWhiteSpace(configured) ? "/data" : configured;
    }

    /// <summary>
    /// Ağ geçidinin yazması gereken dizinleri açılışta oluşturur.
    /// Konteynerde bunlar birim (volume) altında zaten mevcuttur; konteyner
    /// dışında ilk çalıştırmada oluşturulmaları gerekir.
    /// </summary>
    public static void EnsureCreated()
    {
        foreach (var dir in new[] { DataRoot, LogsDirectory, CertificatesDirectory, BackupsDirectory })
        {
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                // Salt-okunur dosya sistemi vb. — açılışı engelleme, uyar ve devam et.
                Console.Error.WriteLine($"[EdgeGateway] '{dir}' dizini oluşturulamadı: {ex.Message}");
            }
        }
    }
}
