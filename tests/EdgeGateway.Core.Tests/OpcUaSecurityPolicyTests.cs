using EdgeGateway.Host.Adapters;
using Opc.Ua;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class OpcUaSecurityPolicyTests
{
    [Fact]
    public void SecureMode_DoesNotFallbackToNoneEndpoint()
    {
        var selected = OpcUaSecurityPolicy.SelectBest(
            new[] { Endpoint(SecurityPolicies.None, MessageSecurityMode.None, 255) },
            requireSecurity: true);

        Assert.Null(selected);
    }

    [Fact]
    public void SecureMode_PrefersSignAndEncrypt()
    {
        var sign = Endpoint(SecurityPolicies.Basic256Sha256, MessageSecurityMode.Sign, 250);
        var encrypted = Endpoint(SecurityPolicies.Basic256Sha256, MessageSecurityMode.SignAndEncrypt, 100);

        var selected = OpcUaSecurityPolicy.SelectBest(new[] { sign, encrypted }, requireSecurity: true);

        Assert.Same(encrypted, selected);
    }

    [Fact]
    public void NonSecureMode_PrefersExplicitNoneEndpoint()
    {
        var secure = Endpoint(SecurityPolicies.Basic256Sha256, MessageSecurityMode.SignAndEncrypt, 255);
        var none = Endpoint(SecurityPolicies.None, MessageSecurityMode.None, 0);

        var selected = OpcUaSecurityPolicy.SelectBest(new[] { secure, none }, requireSecurity: false);

        Assert.Same(none, selected);
    }

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void AutoAcceptUntrusted_IsNeverEnabledForSecureMode(
        bool useSecurity,
        bool configuredAcceptUntrusted,
        bool expected)
    {
        Assert.Equal(
            expected,
            OpcUaSecurityPolicy.ShouldAutoAcceptUntrusted(useSecurity, configuredAcceptUntrusted));
    }

    private static EndpointDescription Endpoint(
        string securityPolicy,
        MessageSecurityMode securityMode,
        byte securityLevel) => new()
        {
            EndpointUrl = "opc.tcp://test:4840",
            SecurityPolicyUri = securityPolicy,
            SecurityMode = securityMode,
            SecurityLevel = securityLevel,
        };
}
