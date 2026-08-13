namespace EdgeGateway.Host.Adapters;

/// <summary>Tracks an outage episode so expected retries log a state change once, not one stack per attempt.</summary>
public sealed class RetryFailureState
{
    private int _failed;
    public bool EnterFailure() => Interlocked.Exchange(ref _failed, 1) == 0;
    public bool EnterHealthy() => Interlocked.Exchange(ref _failed, 0) == 1;
}
