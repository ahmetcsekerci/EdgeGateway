using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Persistent signing identity and trust store for portable configuration packages.
/// The local private key never leaves the data root. Imported packages are accepted
/// only when their signature chains to the local public key or an explicitly configured
/// trusted public-key file; a public key embedded in a package is never auto-trusted.
/// </summary>
public sealed class ConfigurationPackageTrustStore : IConfigurationSignatureVerifier, IConfigurationPackageSigner
{
    private const string PrivateKeyFile = "configuration-package-signing-private.pem";
    private const string PublicKeyFile = "configuration-package-signing-public.pem";

    private readonly IConfiguration _configuration;
    private readonly ILogger<ConfigurationPackageTrustStore> _logger;
    private readonly string _trustDirectory;
    private readonly string _privateKeyPath;
    private readonly string _publicKeyPath;
    private readonly object _keyLock = new();

    public ConfigurationPackageTrustStore(
        IConfiguration configuration,
        ILogger<ConfigurationPackageTrustStore> logger)
    {
        _configuration = configuration;
        _logger = logger;

        var configuredDirectory = configuration["Deployment:ConfigurationPackages:TrustDirectory"];
        _trustDirectory = string.IsNullOrWhiteSpace(configuredDirectory)
            ? Path.Combine(ReleaseStateBootstrap.ResolveStateRoot(configuration), "configuration-packages", "trust")
            : Path.GetFullPath(configuredDirectory);

        var configuredPrivate = configuration["Deployment:ConfigurationPackages:SigningPrivateKeyPemPath"];
        _privateKeyPath = string.IsNullOrWhiteSpace(configuredPrivate)
            ? Path.Combine(_trustDirectory, PrivateKeyFile)
            : Path.GetFullPath(configuredPrivate);

        _publicKeyPath = Path.Combine(_trustDirectory, PublicKeyFile);
    }

    public string SignHash(string sha256Hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        using var rsa = LoadPrivateKey();
        return Convert.ToBase64String(rsa.SignData(
            Encoding.UTF8.GetBytes(sha256Hex),
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pss));
    }

    public bool Verify(ConfigurationPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(package.Signature);
        }
        catch (FormatException)
        {
            return false;
        }

        foreach (var pem in EnumerateTrustedPublicKeys())
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(pem);
                if (rsa.VerifyData(
                    Encoding.UTF8.GetBytes(package.ConfigurationSha256),
                    signature,
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pss))
                    return true;
            }
            catch (Exception ex) when (ex is CryptographicException or ArgumentException)
            {
                _logger.LogWarning(ex, "Ignoring unreadable configuration-package trust key.");
            }
        }

        return false;
    }

    public ConfigurationPackageTrustInfo GetTrustInfo()
    {
        EnsureLocalKeyPair();
        var pem = File.ReadAllText(_publicKeyPath);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        var fingerprint = Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()));
        return new ConfigurationPackageTrustInfo(
            "RSA-PSS-SHA256",
            fingerprint,
            pem,
            EnumerateConfiguredTrustPaths().Count + 1);
    }

    private RSA LoadPrivateKey()
    {
        EnsureLocalKeyPair();
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(File.ReadAllText(_privateKeyPath));
            if (rsa.KeySize < 3072)
                throw new InvalidOperationException("Configuration-package RSA signing key must be at least 3072 bits.");
            return rsa;
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    private IEnumerable<string> EnumerateTrustedPublicKeys()
    {
        EnsureLocalKeyPair();
        yield return File.ReadAllText(_publicKeyPath);

        foreach (var path in EnumerateConfiguredTrustPaths())
        {
            if (!File.Exists(path))
            {
                _logger.LogWarning("Configured configuration-package trust key does not exist: {Path}", path);
                continue;
            }
            yield return File.ReadAllText(path);
        }
    }

    private IReadOnlyList<string> EnumerateConfiguredTrustPaths()
    {
        var paths = _configuration
            .GetSection("Deployment:ConfigurationPackages:TrustedPublicKeyPaths")
            .GetChildren()
            .Select(x => x.Value)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFullPath(x!))
            .ToList();

        var inline = _configuration["Deployment:ConfigurationPackages:TrustedPublicKeyPaths"];
        if (!string.IsNullOrWhiteSpace(inline))
        {
            paths.AddRange(inline.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFullPath));
        }

        return paths.Distinct(StringComparer.Ordinal).ToArray();
    }

    private void EnsureLocalKeyPair()
    {
        lock (_keyLock)
        {
            Directory.CreateDirectory(_trustDirectory);

            if (File.Exists(_privateKeyPath))
            {
                EnsurePublicKeyFromPrivate();
                return;
            }

            var configuredPrivate = _configuration["Deployment:ConfigurationPackages:SigningPrivateKeyPemPath"];
            if (!string.IsNullOrWhiteSpace(configuredPrivate))
                throw new InvalidOperationException($"Configured configuration-package private key '{_privateKeyPath}' does not exist.");

            using var rsa = RSA.Create(3072);
            var privatePem = rsa.ExportPkcs8PrivateKeyPem();
            var publicPem = rsa.ExportSubjectPublicKeyInfoPem();

            WritePrivateKeyCreateNew(_privateKeyPath, privatePem);
            // A HA peer may have won the private-key race; always derive the public
            // key from the persisted winner instead of writing our losing public key.
            EnsurePublicKeyFromPrivate();

            _logger.LogInformation(
                "Generated or loaded persistent configuration-package signing identity at {Path}. Export/share only the public key when another gateway must trust packages from this gateway.",
                _privateKeyPath);
        }
    }

    private void EnsurePublicKeyFromPrivate()
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(_privateKeyPath));
        if (rsa.KeySize < 3072)
            throw new InvalidOperationException("Configuration-package RSA signing key must be at least 3072 bits.");

        var expected = rsa.ExportSubjectPublicKeyInfoPem();
        if (!File.Exists(_publicKeyPath) || !string.Equals(File.ReadAllText(_publicKeyPath).Trim(), expected.Trim(), StringComparison.Ordinal))
        {
            File.WriteAllText(_publicKeyPath, expected, Encoding.ASCII);
            ApplyPublicPermissions(_publicKeyPath);
        }
    }

    private static void WritePrivateKeyCreateNew(string path, string pem)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var bytes = Encoding.ASCII.GetBytes(pem);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another HA member/process won the create-new race.
        }
    }

    private static void ApplyPublicPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    }
}

public sealed record ConfigurationPackageTrustInfo(
    string Algorithm,
    string SigningKeyFingerprintSha256,
    string PublicKeyPem,
    int TrustedKeyCount);
