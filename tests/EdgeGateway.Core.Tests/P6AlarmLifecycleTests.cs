using EdgeGateway.Host.Alarm;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P6AlarmLifecycleTests
{
    [Fact]
    public void ClearedButUnacknowledged_StillRequiresAttention()
    {
        var t0 = DateTimeOffset.Parse("2026-08-12T00:00:00Z");
        var state = AlarmLifecyclePolicy.ConditionCleared(AlarmLifecyclePolicy.Raised(t0), t0.AddSeconds(5));
        Assert.False(state.IsActive);
        Assert.True(state.RequiresOperatorAttention);
        Assert.False(state.CanArchive);
    }

    [Fact]
    public void ClearedAndAcknowledged_CanArchive()
    {
        var t0 = DateTimeOffset.Parse("2026-08-12T00:00:00Z");
        var state = AlarmLifecyclePolicy.Raised(t0);
        state = AlarmLifecyclePolicy.Acknowledge(state, "operator-1", t0.AddSeconds(2));
        state = AlarmLifecyclePolicy.ConditionCleared(state, t0.AddSeconds(3));
        Assert.True(state.CanArchive);
        Assert.Equal("operator-1", state.AcknowledgedBy);
    }

    [Fact]
    public void ReRaisedAlarm_RequiresFreshAcknowledgement()
    {
        var t0 = DateTimeOffset.Parse("2026-08-12T00:00:00Z");
        var state = AlarmLifecyclePolicy.Acknowledge(AlarmLifecyclePolicy.Raised(t0), "operator", t0.AddSeconds(1));
        state = AlarmLifecyclePolicy.ConditionCleared(state, t0.AddSeconds(2));
        state = AlarmLifecyclePolicy.ConditionReturned(state, t0.AddSeconds(3));
        Assert.True(state.IsActive);
        Assert.True(state.RequiresOperatorAttention);
        Assert.Null(state.AcknowledgedAt);
    }

    [Fact]
    public void EmptyActor_IsRejected()
    {
        var state = AlarmLifecyclePolicy.Raised(DateTimeOffset.UtcNow);
        Assert.Throws<ArgumentException>(() => AlarmLifecyclePolicy.Acknowledge(state, " ", state.LastTransitionAt.AddSeconds(1)));
    }

    [Fact]
    public void TimeCannotMoveBackwards()
    {
        var t0 = DateTimeOffset.UtcNow;
        var state = AlarmLifecyclePolicy.Raised(t0);
        Assert.Throws<InvalidOperationException>(() => AlarmLifecyclePolicy.ConditionCleared(state, t0.AddSeconds(-1)));
    }
}
