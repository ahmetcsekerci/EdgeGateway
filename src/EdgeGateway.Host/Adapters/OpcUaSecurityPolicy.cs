using Opc.Ua;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Pure OPC UA endpoint/trust decisions kept separate from the network adapter so
/// security invariants can be unit-tested without opening an OPC UA session.
/// </summary>
internal static class OpcUaSecurityPolicy
{
    public static bool ShouldAutoAcceptUntrusted(bool useSecurity, bool configuredAcceptUntrusted) =>
        !useSecurity && configuredAcceptUntrusted;

    /// <summary>
    /// Secure mode never downgrades to SecurityPolicy=None. It prefers
    /// SignAndEncrypt and then the server-advertised security level.
    /// </summary>
    public static EndpointDescription? SelectBest(
        IEnumerable<EndpointDescription> endpoints,
        bool requireSecurity)
    {
        var available = endpoints.ToList();
        if (available.Count == 0) return null;

        if (requireSecurity)
        {
            return available
                .Where(IsSecure)
                .OrderByDescending(e => e.SecurityMode == MessageSecurityMode.SignAndEncrypt)
                .ThenByDescending(e => e.SecurityLevel)
                .FirstOrDefault();
        }

        var none = available.FirstOrDefault(e =>
            e.SecurityPolicyUri == SecurityPolicies.None
            && e.SecurityMode == MessageSecurityMode.None);

        return none ?? available
            .OrderByDescending(e => e.SecurityLevel)
            .FirstOrDefault();
    }

    private static bool IsSecure(EndpointDescription endpoint) =>
        endpoint.SecurityMode != MessageSecurityMode.None
        && !string.Equals(endpoint.SecurityPolicyUri, SecurityPolicies.None, StringComparison.Ordinal);
}
