using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// Backward-compatible sync-target registration. Without EDGE_SYNC_HTTP_ENDPOINT it
/// is explicitly disabled and never ACKs. When configured, it delegates to the
/// production HTTP store-and-forward transport without changing the composition root.
/// </summary>
public sealed class NoOpSyncTarget : ISyncTarget, IDisposable
{
    private readonly ILogger<NoOpSyncTarget> _logger;
    private readonly HttpClient? _client;
    private readonly ISyncTarget? _configuredTarget;

    public NoOpSyncTarget(ILogger<NoOpSyncTarget> logger)
    {
        _logger = logger;
        var rawEndpoint = Environment.GetEnvironmentVariable("EDGE_SYNC_HTTP_ENDPOINT");
        if (Uri.TryCreate(rawEndpoint, UriKind.Absolute, out var endpoint)
            && endpoint.Scheme is "http" or "https")
        {
            _client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            _configuredTarget = new HttpStoreAndForwardTarget(
                _client,
                endpoint,
                Environment.GetEnvironmentVariable("EDGE_SYNC_HTTP_TOKEN"));
            _logger.LogInformation("Historian store-and-forward enabled for {Endpoint}.", endpoint);
        }
        else if (!string.IsNullOrWhiteSpace(rawEndpoint))
        {
            _logger.LogError("EDGE_SYNC_HTTP_ENDPOINT is invalid; historian sync remains fail-closed.");
        }
    }

    public Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
    {
        if (_configuredTarget is not null)
            return _configuredTarget.PushAsync(records, cancellationToken);

        const string message = "Historian sync target is not configured; delivery was not acknowledged.";
        _logger.LogWarning("{Message} Pending rows: {Count}.", message, records.Count);
        return Task.FromResult(SyncResult.Fail(message));
    }

    public void Dispose() => _client?.Dispose();
}
