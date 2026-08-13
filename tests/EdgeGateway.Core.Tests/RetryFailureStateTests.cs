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
    }
}
