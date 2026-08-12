using EdgeGateway.Host.Deployment;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P8ReleaseCompatibilityTests
{
    [Fact]
    public void SameRelease_IsCompatible()
    {
        var id = new ReleaseIdentity(1, 4, 12);
        var result = ReleaseCompatibilityPolicy.Evaluate(id, id);
        Assert.Equal(ReleaseCompatibilityDecision.Compatible, result.Decision);
        Assert.True(result.CanStart);
    }

    [Fact]
    public void OlderSchema_RequiresForwardMigration()
    {
        var result = ReleaseCompatibilityPolicy.Evaluate(
            new ReleaseIdentity(1, 5, 13), new ReleaseIdentity(1, 4, 12));
        Assert.Equal(ReleaseCompatibilityDecision.RequiresMigration, result.Decision);
        Assert.True(result.CanStart);
    }

    [Fact]
    public void FutureSchema_IsRejected()
    {
        var result = ReleaseCompatibilityPolicy.Evaluate(
            new ReleaseIdentity(1, 4, 12), new ReleaseIdentity(1, 5, 13));
        Assert.Equal(ReleaseCompatibilityDecision.RejectFutureSchema, result.Decision);
        Assert.False(result.CanStart);
    }

    [Fact]
    public void MajorMismatch_IsRejected()
    {
        var result = ReleaseCompatibilityPolicy.Evaluate(
            new ReleaseIdentity(2, 0, 20), new ReleaseIdentity(1, 9, 20));
        Assert.Equal(ReleaseCompatibilityDecision.RejectMajorMismatch, result.Decision);
    }

    [Fact]
    public void MinorDowngrade_RequiresExplicitOverride()
    {
        var binary = new ReleaseIdentity(1, 3, 12);
        var persisted = new ReleaseIdentity(1, 4, 12);
        Assert.Equal(ReleaseCompatibilityDecision.RejectUnsafeDowngrade,
            ReleaseCompatibilityPolicy.Evaluate(binary, persisted).Decision);
        Assert.True(ReleaseCompatibilityPolicy.Evaluate(binary, persisted, allowExplicitDowngrade: true).CanStart);
    }

    [Fact]
    public void EnsureCanStart_FailsClosed()
    {
        Assert.Throws<InvalidOperationException>(() => ReleaseCompatibilityPolicy.EnsureCanStart(
            new ReleaseIdentity(1, 1, 5), new ReleaseIdentity(1, 2, 6)));
    }
}
