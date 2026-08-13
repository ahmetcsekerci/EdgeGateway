using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Scada;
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
    private readonly AlarmEvaluatorService _alarmEvaluator;
    private readonly IGatewayLeadership _leadership;
    private readonly ILogger<AdapterHostedService> _logger;

    public AdapterHostedService(
        AdapterManager manager,
        ProtocolAdapterRegistry registry,
        AlarmEvaluatorService alarmEvaluator,
        IGatewayLeadership leadership,
        ILogger<AdapterHostedService> logger)
    {
        _manager = manager;
        _registry = registry;
        _alarmEvaluator = alarmEvaluator;
        _leadership = leadership;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Never let synchronously-completing leadership/adapter calls run inside
        // BackgroundService.StartAsync. Yield first so Kestrel can bind and the
        // management liveness contract stays independent of field equipment.
        await Task.Yield();
        try
        {
            await _leadership.WaitUntilReadyAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        bool? wasLeader = null;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (!stoppingToken.IsCancellationRequested)
        {
            var isLeader = _leadership.IsLeader;
            if (wasLeader != isLeader)
            {
                try
                {
                    if (isLeader)
                    {
                        // The passive replica may contain newer alarm rules and adapter
                        // definitions. Reload both before accepting live telemetry.
                        await _alarmEvaluator.ReloadRulesAsync(stoppingToken);
                        await _manager.ReloadAndStartAllAsync(stoppingToken);
                        _logger.LogWarning(
                            "HA active role acquired; protocol adapters and alarm processing are enabled.");
                    }
                    else
                    {
                        await _manager.StopAllAsync(stoppingToken);
                        _logger.LogWarning(
                            "HA passive role acquired; protocol adapters and alarm processing are disabled.");
                    }

                    wasLeader = isLeader;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "HA rolü için adaptör geçişi uygulanamadı; yeniden denenecek.");
                }
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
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
