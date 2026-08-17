using EdgeGateway.Host.Adapters;

namespace EdgeGateway.Core.Tests;

public sealed class RetryFailureStateTests
{
    [Fact]
    public void ReportsOnlyOutageAndRecoveryTransitions()
    {
        var state = new RetryFailureState();
        Assert.True(state.EnterFailure());
        Assert.False(state.EnterFailure());
        Assert.True(state.EnterHealthy());
        Assert.False(state.EnterHealthy());
        Assert.True(state.EnterFailure());
        Assert.Equal(3, state.AttemptCount);
        Assert.Equal(2, state.OutageCount);
        Assert.True(state.IsOutage);
    }

    [Fact]
    public void RetainsBoundedOperationalDetailsAcrossRepeatedFailures()
    {
        var state = new RetryFailureState();
        var first = new DateTimeOffset(2026, 8, 13, 10, 0, 0, TimeSpan.Zero);
        Assert.True(state.EnterFailure("connection refused", first));
        Assert.False(state.EnterFailure("timed out", first.AddSeconds(5)));
        Assert.Equal(2, state.AttemptCount);
        Assert.Equal(1, state.OutageCount);
        Assert.Equal("timed out", state.LastError);
        Assert.Equal(first.AddSeconds(5), state.LastFailureAt);
        Assert.Equal(first, state.LastTransitionAt);
        Assert.True(state.EnterHealthy(first.AddSeconds(6)));
        Assert.False(state.IsOutage);
        Assert.Equal(first.AddSeconds(6), state.LastTransitionAt);
    }
}
