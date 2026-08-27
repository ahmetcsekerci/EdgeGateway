using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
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
    [InlineData("GET", "/api/config", RbacRoleLevel.Supervisor)]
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

    [Fact]
    public void RuntimeConfigResponse_RemovesWriteOnlyMqttPassword()
    {
        var safe = ApiEndpoints.ToSafeConfig(new RuntimeConfig
        {
            MqttHost = "broker.internal",
            MqttUsername = "edge-user",
            MqttPassword = "must-not-leave-the-api",
        });

        Assert.Equal("broker.internal", safe.MqttHost);
        Assert.Equal("edge-user", safe.MqttUsername);
        Assert.Equal(string.Empty, safe.MqttPassword);
    }

    [Fact]
    public void RuntimeConfigUpdate_RejectsInvalidCandidateWithoutMutatingCurrentOrSecret()
    {
        var current = new RuntimeConfig
        {
            Deadband = 0.25,
            MqttPassword = "retained-secret",
        };
        var incoming = RuntimeConfigStore.Clone(current);
        incoming.Deadband = -1;
        incoming.MqttPassword = string.Empty;

        var accepted = ApiEndpoints.TryCreateRuntimeConfigUpdate(
            current, incoming, out var candidate, out var error);

        Assert.False(accepted);
        Assert.Contains("deadband", error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0.25, current.Deadband);
        Assert.Equal("retained-secret", current.MqttPassword);
        Assert.Equal("retained-secret", candidate.MqttPassword);
    }

    [Fact]
    public void RuntimeConfigUpdate_AcceptsValidCandidateAndPreservesWriteOnlySecret()
    {
        var current = new RuntimeConfig { MqttPassword = "retained-secret" };
        var incoming = RuntimeConfigStore.Clone(current);
        incoming.Deadband = 0.75;
        incoming.MqttPassword = string.Empty;

        var accepted = ApiEndpoints.TryCreateRuntimeConfigUpdate(
            current, incoming, out var candidate, out var error);

        Assert.True(accepted, error);
        Assert.Equal(0.75, candidate.Deadband);
        Assert.Equal("retained-secret", candidate.MqttPassword);
        Assert.NotSame(current, candidate);
    }
}
