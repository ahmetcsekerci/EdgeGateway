using System.Security.Cryptography;
using System.Text;

namespace EdgeGateway.Core.Deployment;

public sealed record ConfigurationTarget(string GatewayId, string SiteId, string MinimumSoftwareVersion, int MinimumSchema, int MaximumSchema);
public sealed record ConfigurationPackage(string PackageId, string Version, ConfigurationTarget Target,
    string ConfigurationJson, string ConfigurationSha256, string Signature, string? SiteProfile);
public sealed record ConfigurationPreflight(bool Accepted, IReadOnlyList<string> Errors);
public interface IConfigurationSignatureVerifier { bool Verify(ConfigurationPackage package); }

public sealed class RsaConfigurationSignatureVerifier(RSA publicKey) : IConfigurationSignatureVerifier
{
    public bool Verify(ConfigurationPackage package) => publicKey.VerifyData(
        Encoding.UTF8.GetBytes(package.ConfigurationSha256), Convert.FromBase64String(package.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
}

public static class ConfigurationPackagePolicy
{
    public static ConfigurationPreflight Preflight(ConfigurationPackage package, IConfigurationSignatureVerifier verifier,
        string gatewayId, string siteId, Version softwareVersion, int schema)
    {
        var errors = new List<string>();
        var actualHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(package.ConfigurationJson)));
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actualHash), Convert.FromHexString(package.ConfigurationSha256))) errors.Add("Configuration hash mismatch.");
        if (!verifier.Verify(package)) errors.Add("Package signature is invalid.");
        if (package.Target.GatewayId != "*" && package.Target.GatewayId != gatewayId) errors.Add("Gateway target mismatch.");
        if (package.Target.SiteId != "*" && package.Target.SiteId != siteId) errors.Add("Site target mismatch.");
        if (schema < package.Target.MinimumSchema || schema > package.Target.MaximumSchema) errors.Add("Schema is incompatible.");
        if (softwareVersion < Version.Parse(package.Target.MinimumSoftwareVersion)) errors.Add("Software version is incompatible.");
        return new(errors.Count == 0, errors);
    }
}

public sealed record ConfigurationDeploymentAudit(DateTimeOffset At, string PackageId, string Actor, string Outcome, string Detail);
