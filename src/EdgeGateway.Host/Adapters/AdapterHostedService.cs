using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Çok-cihazlı adaptör açılış servisi. Kalıcı adaptör örneklerini
/// <see cref="AdapterManager"/> aracılığıyla kayıt defterine yükler, etiketleri
/// dağıtır ve autostart örneklerini başlatır. Yaşam döngüsü CRUD işlemleri
/// çalışma zamanında <see cref="AdapterManager"/> üzerinden yürütülür.
///
/// ÖNEMLİ: Kayıt defteri doldurma işi burada tetiklenir. Keşif tarayıcısı
/// (<see cref="DiscoveryScanner"/>) ve /api/monitoring/status uç noktası
/// adaptörleri bu kayıt defteri üzerinden bulur.
/// </summary>
public sealed class AdapterHostedService : BackgroundService
{
    private readonly AdapterManager _manager;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly ILogger<AdapterHostedService> _logger;

    public AdapterHostedService(
        AdapterManager manager,
        ProtocolAdapterRegistry registry,
        ILogger<AdapterHostedService> logger)
    {
        _manager = manager;
        _registry = registry;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Kalıcı örnekleri yükle (gerekirse varsayılanlarla tohumla), kaydet,
        // etiketleri dağıt ve autostart olanları başlat.
        try
        {
            await _manager.StartAllAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Adaptör örnekleri başlatılamadı.");
        }

        // Adaptörler arka planda çalışmaya devam eder; servis durdurulana kadar bekle.
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Beklenen kapanış akışı.
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var entry in _registry.GetAll())
        {
            try
            {
                await entry.Adapter.StopAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Adaptör '{Name}' durdurulurken hata oluştu.", entry.Adapter.InstanceName);
            }
        }

        await base.StopAsync(cancellationToken);
    }
}
