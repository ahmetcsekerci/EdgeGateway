using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// ISyncTarget'ın "no-op" (işlem yapmayan) uygulaması.
/// Gerçek yedekleme hedefi (NAS/S3/Blob) yapılandırılmadığı durumda
/// DataSyncWorker'ın başlatılabilmesi için kullanılır.
/// </summary>
public sealed class NoOpSyncTarget : ISyncTarget
{
    private readonly ILogger<NoOpSyncTarget> _logger;

    public NoOpSyncTarget(ILogger<NoOpSyncTarget> logger)
    {
        _logger = logger;
    }

    public Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("NoOpSyncTarget: {Count} kayıt işlenmeden geçildi.", records.Count);
        return Task.FromResult(SyncResult.Ok());
    }
}