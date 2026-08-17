using EdgeGateway.Host.Api;
using EdgeGateway.Host.Scada;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P2SecurityTests
{
    [Theory]
    [InlineData("POST", "/api/auth/login", null)]
    [InlineData("GET", "/api/monitoring/snapshots", RbacRoleLevel.Viewer)]
    [InlineData("POST", "/api/tags/42/select", RbacRoleLevel.Operator)]
    [InlineData("POST", "/api/tags/42/write", RbacRoleLevel.Operator)]
    [InlineData("GET", "/api/tags/write-logs", RbacRoleLevel.Supervisor)]
    [InlineData("PUT", "/api/config", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/layouts", RbacRoleLevel.Admin)]
    [InlineData("POST", "/api/new-future-mutation", RbacRoleLevel.Supervisor)]
    [InlineData("GET", "/api/new-future-read", RbacRoleLevel.Viewer)]
    public void NativeApiPolicy_IsSecureByDefault(string method, string path, RbacRoleLevel? expected)
    {
        Assert.Equal(expected, ApiAccessPolicy.MinimumRoleFor(method, new PathString(path)));
    }

    [Fact]
    public void AuditHashChain_BindsPreviousEntryAndReason()
    {
        const string ts = "2026-08-11T12:00:00.0000000+00:00";
        var first = ControlAuditChain.Compute("", "Pump.Speed", "ns=2;s=Pump.Speed", 1, 2, "alice", "CommandSucceeded", null, "commissioning", ts);
        var second = ControlAuditChain.Compute(first, "Pump.Speed", "ns=2;s=Pump.Speed", 2, 3, "alice", "CommandSucceeded", null, "commissioning", ts);
        var tampered = ControlAuditChain.Compute(first, "Pump.Speed", "ns=2;s=Pump.Speed", 2, 4, "alice", "CommandSucceeded", null, "commissioning", ts);

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, tampered);
        Assert.Equal(64, second.Length);
    }
}
