using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// Explicit disabled target. It never acknowledges delivery, so historian cursors
/// cannot advance while no durable external target is configured.
/// </summary>
public sealed class NoOpSyncTarget : ISyncTarget
{
    private readonly ILogger<NoOpSyncTarget> _logger;

    public NoOpSyncTarget(ILogger<NoOpSyncTarget> logger) => _logger = logger;

    public Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
    {
        const string message = "Historian sync target is not configured; delivery was not acknowledged.";
        _logger.LogWarning("{Message} Pending rows: {Count}.", message, records.Count);
        return Task.FromResult(SyncResult.Fail(message));
    }
}
