namespace EdgeGateway.Host.HighAvailability;

/// <summary>
/// Forces durable HA replication before an externally visible side effect.
/// Implementations return <see langword="false"/> when leadership fencing or
/// replica publication fails, allowing callers to fail closed instead of issuing a
/// notification that a takeover could repeat from stale state.
/// </summary>
public interface IHaReplicationBarrier
{
    Task<bool> FlushBeforeSideEffectAsync(CancellationToken ct = default);
}
