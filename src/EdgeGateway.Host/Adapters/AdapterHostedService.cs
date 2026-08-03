using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Kayıtlı protokol adaptörlerini ana işlem hattına (<see cref="IngestionWorker"/>)
/// bağlayan ve adaptörün yaşam döngüsünü yöneten arka plan servisi.
/// </summary>
public sealed class AdapterHostedService : BackgroundService
{
    private readonly IProtocolAdapter _adapter;
    private readonly IngestionWorker _ingestionWorker;
    private readonly ILogger<AdapterHostedService> _logger;

    public AdapterHostedService(IProtocolAdapter adapter, IngestionWorker ingestionWorker, ILogger<AdapterHostedService> logger)
    {
        _adapter = adapter;
        _ingestionWorker = ingestionWorker;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _adapter.StartAsync(_ingestionWorker.Writer, stoppingToken);
        _logger.LogInformation("Adaptör '{Name}' veri hattına bağlandı.", _adapter.InstanceName);

        // Adaptör arka planda çalışmaya devam eder; servis durdurulana kadar bekle.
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
        try
        {
            await _adapter.StopAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Adaptör '{Name}' durdurulurken hata oluştu.", _adapter.InstanceName);
        }

        await base.StopAsync(cancellationToken);
    }
}
