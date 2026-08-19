using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Deployment;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Persistent signing identity and trust store for portable configuration packages.
/// The local private key never leaves the data root. Imported packages are accepted
/// only when their signature chains to the local public key or an explicitly trusted
/// public key; a public key embedded in a package is never auto-trusted.
/// </summary>
public sealed class ConfigurationPackageTrustStore : IConfigurationSignatureVerifier, IConfigurationPackageSigner
{
    private const string PrivateKeyFile = "configuration-package-signing-private.pem";
    private const string PublicKeyFile = "configuration-package-signing-public.pem";

    private readonly IConfiguration _configuration;
    private readonly ILogger<ConfigurationPackageTrustStore> _logger;
    private readonly string _trustDirectory;
    private readonly string _managedTrustDirectory;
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
        _managedTrustDirectory = Path.Combine(_trustDirectory, "trusted");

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
        try { signature = Convert.FromBase64String(package.Signature); }
        catch (FormatException) { return false; }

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
        var local = ReadKeyInfo(_publicKeyPath, "Local signing identity", false, "local");
        return new ConfigurationPackageTrustInfo(
            "RSA-PSS-SHA256",
            local.FingerprintSha256,
            File.ReadAllText(_publicKeyPath),
            ListTrustedKeys().Count);
    }

    /// <summary>Returns public-key metadata only; private key material is never exposed.</summary>
    public IReadOnlyList<ConfigurationTrustedKeyInfo> ListTrustedKeys()
    {
        EnsureLocalKeyPair();
        Directory.CreateDirectory(_managedTrustDirectory);
        var result = new List<ConfigurationTrustedKeyInfo>
        {
            ReadKeyInfo(_publicKeyPath, "Local signing identity", false, "local")
        };

        foreach (var path in Directory.GetFiles(_managedTrustDirectory, "*.pem", SearchOption.TopDirectoryOnly)
                     .OrderBy(x => x, StringComparer.Ordinal))
        {
            try { result.Add(ReadKeyInfo(path, Path.GetFileNameWithoutExtension(path), true, "managed")); }
            catch (Exception ex) when (ex is CryptographicException or IOException or ArgumentException)
            { _logger.LogWarning(ex, "Ignoring unreadable managed configuration trust key {Path}.", path); }
        }

        foreach (var path in EnumerateConfiguredTrustPaths())
        {
            if (!File.Exists(path)) continue;
            try { result.Add(ReadKeyInfo(path, Path.GetFileName(path), false, "configured")); }
            catch (Exception ex) when (ex is CryptographicException or IOException or ArgumentException)
            { _logger.LogWarning(ex, "Ignoring unreadable configured configuration trust key {Path}.", path); }
        }

        return result.GroupBy(x => x.FingerprintSha256, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.First()).OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public ConfigurationTrustedKeyInfo TrustPublicKey(string publicKeyPem, string? label = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyPem);
        EnsureLocalKeyPair();
        Directory.CreateDirectory(_managedTrustDirectory);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);
        if (rsa.KeySize < 3072)
            throw new InvalidOperationException("Configuration-package trusted RSA public keys must be at least 3072 bits.");
        var canonical = rsa.ExportSubjectPublicKeyInfoPem();
        var fingerprint = Fingerprint(rsa);
        var path = Path.Combine(_managedTrustDirectory, fingerprint + ".pem");
        File.WriteAllText(path, canonical, Encoding.ASCII);
        ApplyPublicPermissions(path);
        _logger.LogWarning("Configuration-package public key {Fingerprint} was added to managed trust.", fingerprint);
        return new ConfigurationTrustedKeyInfo(
            fingerprint,
            NormalizeLabel(label, fingerprint),
            rsa.KeySize,
            true,
            "managed");
    }

    public bool RemoveManagedTrustedKey(string fingerprintSha256)
    {
        var fingerprint = NormalizeFingerprint(fingerprintSha256);
        var local = GetTrustInfo().SigningKeyFingerprintSha256;
        if (string.Equals(fingerprint, local, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The local signing identity cannot be removed from trust.");
        var path = Path.Combine(_managedTrustDirectory, fingerprint + ".pem");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        _logger.LogWarning("Configuration-package managed trust key {Fingerprint} was removed.", fingerprint);
        return true;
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
        catch { rsa.Dispose(); throw; }
    }

    private IEnumerable<string> EnumerateTrustedPublicKeys()
    {
        EnsureLocalKeyPair();
        yield return File.ReadAllText(_publicKeyPath);

        Directory.CreateDirectory(_managedTrustDirectory);
        foreach (var path in Directory.GetFiles(_managedTrustDirectory, "*.pem", SearchOption.TopDirectoryOnly))
            yield return File.ReadAllText(path);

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
        var paths = _configuration.GetSection("Deployment:ConfigurationPackages:TrustedPublicKeyPaths")
            .GetChildren().Select(x => x.Value).Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFullPath(x!)).ToList();
        var inline = _configuration["Deployment:ConfigurationPackages:TrustedPublicKeyPaths"];
        if (!string.IsNullOrWhiteSpace(inline))
            paths.AddRange(inline.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFullPath));
        return paths.Distinct(StringComparer.Ordinal).ToArray();
    }

    private void EnsureLocalKeyPair()
    {
        lock (_keyLock)
        {
            Directory.CreateDirectory(_trustDirectory);
            Directory.CreateDirectory(_managedTrustDirectory);
            if (File.Exists(_privateKeyPath)) { EnsurePublicKeyFromPrivate(); return; }

            var configuredPrivate = _configuration["Deployment:ConfigurationPackages:SigningPrivateKeyPemPath"];
            if (!string.IsNullOrWhiteSpace(configuredPrivate))
                throw new InvalidOperationException($"Configured configuration-package private key '{_privateKeyPath}' does not exist.");

            using var rsa = RSA.Create(3072);
            WritePrivateKeyCreateNew(_privateKeyPath, rsa.ExportPkcs8PrivateKeyPem());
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

    private static ConfigurationTrustedKeyInfo ReadKeyInfo(string path, string label, bool removable, string source)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(path));
        return new ConfigurationTrustedKeyInfo(Fingerprint(rsa), label, rsa.KeySize, removable, source);
    }

    private static string Fingerprint(RSA rsa) => Convert.ToHexString(SHA256.HashData(rsa.ExportSubjectPublicKeyInfo()));
    private static string NormalizeFingerprint(string value)
    {
        var normalized = (value ?? string.Empty).Replace(":", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 public-key fingerprint is required.", nameof(value));
        return normalized;
    }
    private static string NormalizeLabel(string? value, string fallback)
    {
        var result = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (result.Length > 120) result = result[..120];
        return string.IsNullOrWhiteSpace(result) ? fallback : result;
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
        catch (IOException) when (File.Exists(path)) { }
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

public sealed record ConfigurationTrustedKeyInfo(
    string FingerprintSha256,
    string Label,
    int KeySize,
    bool Removable,
    string Source);
