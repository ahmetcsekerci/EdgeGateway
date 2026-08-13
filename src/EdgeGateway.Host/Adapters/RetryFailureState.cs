namespace EdgeGateway.Host.Adapters;

public interface IAdapterOutageDiagnostics
{
    RetryFailureState OutageDiagnostics { get; }
}

/// <summary>Tracks an outage episode so expected retries log a state change once, not one stack per attempt.</summary>
public sealed class RetryFailureState
{
    private int _failed;
    private long _attemptCount;
    private long _outageCount;
    private string? _lastError;
    private DateTimeOffset? _lastFailureAt;
    private DateTimeOffset? _lastTransitionAt;

    public long AttemptCount => Interlocked.Read(ref _attemptCount);
    public long OutageCount => Interlocked.Read(ref _outageCount);
    public string? LastError => Volatile.Read(ref _lastError);
    public DateTimeOffset? LastFailureAt => _lastFailureAt;
    public DateTimeOffset? LastTransitionAt => _lastTransitionAt;
    public bool IsOutage => Volatile.Read(ref _failed) == 1;

    public bool EnterFailure(string? error = null, DateTimeOffset? at = null)
    {
        Interlocked.Increment(ref _attemptCount);
        Volatile.Write(ref _lastError, error);
        _lastFailureAt = at ?? DateTimeOffset.UtcNow;
        if (Interlocked.Exchange(ref _failed, 1) != 0) return false;
        Interlocked.Increment(ref _outageCount);
        _lastTransitionAt = _lastFailureAt;
        return true;
    }

    public bool EnterHealthy(DateTimeOffset? at = null)
    {
        if (Interlocked.Exchange(ref _failed, 0) != 1) return false;
        _lastTransitionAt = at ?? DateTimeOffset.UtcNow;
        return true;
    }
}
