using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Kayıtlı protokol adaptörlerini <see cref="ProtocolAdapterRegistry"/>'ye ekleyen,
/// veri hattına (<see cref="IngestionWorker"/>) bağlayan ve yaşam döngülerini
/// yöneten arka plan servisi.
///
/// ÖNEMLİ: Kayıt defteri doldurma işi burada yapılır. Keşif tarayıcısı
/// (<see cref="DiscoveryScanner"/>) ve /api/monitoring/status uç noktası
/// adaptörleri bu kayıt defteri üzerinden bulur.
/// </summary>
public sealed class AdapterHostedService : BackgroundService
{
    private readonly IEnumerable<IProtocolAdapter> _adapters;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly IngestionWorker _ingestionWorker;
    private readonly AdapterTagSynchronizer _tagSynchronizer;
    private readonly ILogger<AdapterHostedService> _logger;

    public AdapterHostedService(
        IEnumerable<IProtocolAdapter> adapters,
        ProtocolAdapterRegistry registry,
        IngestionWorker ingestionWorker,
        AdapterTagSynchronizer tagSynchronizer,
        ILogger<AdapterHostedService> logger)
    {
        _adapters = adapters;
        _registry = registry;
        _ingestionWorker = ingestionWorker;
        _tagSynchronizer = tagSynchronizer;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 1) Tüm adaptörleri kayıt defterine ekle. Keşif ve izleme buna bağlıdır,
        //    bu nedenle bağlantı kurulmadan ÖNCE yapılır.
        foreach (var adapter in _adapters)
        {
            try
            {
                _registry.Register(new RegisteredAdapter(adapter, adapter.Configuration));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Adaptör '{Name}' kayıt defterine eklenemedi.", adapter.InstanceName);
            }
        }

        _logger.LogInformation(
            "{Count} protokol adaptörü kaydedildi: {Names}",
            _registry.GetAll().Count,
            string.Join(", ", _registry.GetAll().Select(a => $"{a.Configuration.InstanceName}[{a.Adapter.AdapterType}]")));

        // 2) Veritabanındaki etiketleri adaptörlere dağıt (abonelik setini kur).
        try
        {
            await _tagSynchronizer.SynchronizeAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Açılışta etiket senkronizasyonu başarısız.");
        }

        // 3) AutoStart adaptörlerini başlat. Bir adaptörün bağlanamaması
        //    (örn. OPC UA sunucusu henüz ayakta değil) ağ geçidini ÇÖKERTMEZ;
        //    arka planda üstel geri çekilme ile yeniden denenir.
        var startTasks = _registry.GetAll()
            .Where(entry => entry.Configuration.AutoStart)
            .Select(entry => StartWithRetryAsync(entry, stoppingToken))
            .ToList();

        await Task.WhenAll(startTasks);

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

    /// <summary>
    /// Bir adaptörü üstel geri çekilme ile başlatmayı dener. Başarısız olursa
    /// istisna yutulur; ağ geçidinin geri kalanı çalışmaya devam eder.
    /// </summary>
    private async Task StartWithRetryAsync(RegisteredAdapter entry, CancellationToken ct)
    {
        const int initialDelayMs = 2000;
        const int maxDelayMs = 60000;
        const double multiplier = 2.0;

        var delay = initialDelayMs;
        var attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            attempt++;
            try
            {
                await entry.Adapter.StartAsync(_ingestionWorker.Writer, ct);
                _logger.LogInformation(
                    "Adaptör '{Name}' veri hattına bağlandı (deneme {Attempt}).",
                    entry.Adapter.InstanceName, attempt);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Adaptör '{Name}' başlatılamadı (deneme {Attempt}). {Delay}ms sonra yeniden denenecek.",
                    entry.Adapter.InstanceName, attempt, delay);

                try
                {
                    await Task.Delay(delay, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                delay = (int)Math.Min(delay * multiplier, maxDelayMs);
            }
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
