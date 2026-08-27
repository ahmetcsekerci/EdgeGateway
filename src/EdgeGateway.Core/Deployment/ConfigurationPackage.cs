using System.Security.Cryptography;
using System.Text;

namespace EdgeGateway.Core.Deployment;

public sealed record ConfigurationTarget(
    string GatewayId,
    string SiteId,
    string MinimumSoftwareVersion,
    int MinimumSchema,
    int MaximumSchema);

public sealed record ConfigurationPackage(
    string PackageId,
    string Version,
    ConfigurationTarget Target,
    string ConfigurationJson,
    string ConfigurationSha256,
    string Signature,
    string? SiteProfile);

public sealed record ConfigurationPreflight(bool Accepted, IReadOnlyList<string> Errors);

public interface IConfigurationSignatureVerifier
{
    bool Verify(ConfigurationPackage package);
}

public interface IConfigurationPackageSigner
{
    string SignHash(string sha256Hex);
}

/// <summary>
/// Verifies a package against a trusted RSA public key. Invalid Base64, key errors and
/// malformed signatures are treated as an ordinary verification failure instead of
/// escaping as an exception into an import endpoint.
/// </summary>
public sealed class RsaConfigurationSignatureVerifier(RSA publicKey) : IConfigurationSignatureVerifier
{
    public bool Verify(ConfigurationPackage package)
    {
        try
        {
            return publicKey.VerifyData(
                Encoding.UTF8.GetBytes(package.ConfigurationSha256),
                Convert.FromBase64String(package.Signature),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pss);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>Signs the canonical SHA-256 text using an RSA private key.</summary>
public sealed class RsaConfigurationPackageSigner(RSA privateKey) : IConfigurationPackageSigner
{
    public string SignHash(string sha256Hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        return Convert.ToBase64String(privateKey.SignData(
            Encoding.UTF8.GetBytes(sha256Hex),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pss));
    }
}

public static class ConfigurationPackageFactory
{
    /// <summary>
    /// Creates a signed immutable envelope around an already-canonicalized logical
    /// configuration document. Signing is deliberately separate from serialization so
    /// the exact bytes reviewed by engineering are the bytes whose hash is trusted.
    /// </summary>
    public static ConfigurationPackage CreateSigned(
        string packageId,
        string version,
        ConfigurationTarget target,
        string configurationJson,
        IConfigurationPackageSigner signer,
        string? siteProfile = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationJson);
        ArgumentNullException.ThrowIfNull(signer);

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(configurationJson)));
        return new ConfigurationPackage(
            packageId.Trim(),
            version.Trim(),
            target,
            configurationJson,
            hash,
            signer.SignHash(hash),
            string.IsNullOrWhiteSpace(siteProfile) ? null : siteProfile.Trim());
    }
}

public static class ConfigurationPackagePolicy
{
    public const int MaximumConfigurationBytes = 16 * 1024 * 1024;

    public static ConfigurationPreflight Preflight(
        ConfigurationPackage package,
        IConfigurationSignatureVerifier verifier,
        string gatewayId,
        string siteId,
        Version softwareVersion,
        int schema)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(softwareVersion);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(package.PackageId)) errors.Add("Package ID is required.");
        else if (package.PackageId.Length > 128) errors.Add("Package ID exceeds the supported length.");
        if (string.IsNullOrWhiteSpace(package.Version)) errors.Add("Package version is required.");
        else if (package.Version.Length > 64) errors.Add("Package version exceeds the supported length.");
        if (string.IsNullOrWhiteSpace(package.ConfigurationJson)) errors.Add("Configuration payload is required.");
        else if (Encoding.UTF8.GetByteCount(package.ConfigurationJson) > MaximumConfigurationBytes)
            errors.Add($"Configuration payload exceeds {MaximumConfigurationBytes} bytes.");
        if (package.SiteProfile?.Length > 256) errors.Add("Site profile exceeds the supported length.");
        if (package.Target is null)
        {
            errors.Add("Configuration target is required.");
            return new ConfigurationPreflight(false, errors);
        }

        if (!TryValidateHash(package, errors))
        {
            // A malformed/tampered digest cannot have a meaningful trusted signature.
            // Still return a deterministic signature error so operators see both gates.
            errors.Add("Package signature is invalid.");
        }
        else if (!verifier.Verify(package))
        {
            errors.Add("Package signature is invalid.");
        }

        if (package.Target.GatewayId != "*" &&
            !string.Equals(package.Target.GatewayId, gatewayId, StringComparison.Ordinal))
            errors.Add("Gateway target mismatch.");
        if (package.Target.GatewayId.Length > 256 || package.Target.SiteId.Length > 256)
            errors.Add("Configuration target identity exceeds the supported length.");

        if (package.Target.SiteId != "*" &&
            !string.Equals(package.Target.SiteId, siteId, StringComparison.Ordinal))
            errors.Add("Site target mismatch.");

        if (package.Target.MinimumSchema < 0 || package.Target.MaximumSchema < package.Target.MinimumSchema)
            errors.Add("Package schema range is invalid.");
        else if (schema < package.Target.MinimumSchema || schema > package.Target.MaximumSchema)
            errors.Add("Schema is incompatible.");

        if (!Version.TryParse(package.Target.MinimumSoftwareVersion, out var minimumSoftwareVersion))
            errors.Add("Minimum software version is invalid.");
        else if (softwareVersion < minimumSoftwareVersion)
            errors.Add("Software version is incompatible.");

        return new ConfigurationPreflight(errors.Count == 0, errors);
    }

    private static bool TryValidateHash(ConfigurationPackage package, List<string> errors)
    {
        byte[] claimed;
        try
        {
            claimed = Convert.FromHexString(package.ConfigurationSha256);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            errors.Add("Configuration hash is malformed.");
            return false;
        }

        if (claimed.Length != SHA256.HashSizeInBytes)
        {
            errors.Add("Configuration hash is malformed.");
            return false;
        }

        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(package.ConfigurationJson));
        if (!CryptographicOperations.FixedTimeEquals(actual, claimed))
        {
            errors.Add("Configuration hash mismatch.");
            return false;
        }

        return true;
    }
}

public sealed record ConfigurationDeploymentAudit(
    DateTimeOffset At,
    string PackageId,
    string Actor,
    string Outcome,
    string Detail);
