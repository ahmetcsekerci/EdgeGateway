using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EdgeGateway.Core.Security;

public enum CertificateTrustState { Pending, Trusted, Rejected }
public enum CertificateExpiryStatus { Valid, Expiring, Expired }

public sealed record CertificateInventoryItem(string Id, string Subject, string Sha256Fingerprint,
    DateTimeOffset NotBefore, DateTimeOffset NotAfter, CertificateTrustState TrustState)
{
    public CertificateExpiryStatus ExpiryStatus(DateTimeOffset now, TimeSpan warning) =>
        NotAfter <= now ? CertificateExpiryStatus.Expired :
        NotAfter <= now.Add(warning) ? CertificateExpiryStatus.Expiring : CertificateExpiryStatus.Valid;

    public static CertificateInventoryItem FromCertificate(X509Certificate2 certificate, CertificateTrustState trust) =>
        new(certificate.Thumbprint, certificate.Subject,
            Convert.ToHexString(SHA256.HashData(certificate.RawData)), certificate.NotBefore, certificate.NotAfter, trust);
}

public interface ISecretProvider { ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default); }

public sealed class EnvironmentSecretProvider(string prefix = "EDGE_SECRET_") : ISecretProvider
{
    public ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Environment.GetEnvironmentVariable(prefix + Normalize(name)));
    private static string Normalize(string value) => value.ToUpperInvariant().Replace('-', '_').Replace(':', '_');
}

/// <summary>Reads Docker-style secret files without ever enumerating or returning secret metadata.</summary>
public sealed class FileSecretProvider(string root) : ISecretProvider
{
    public async ValueTask<string?> GetSecretAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
            throw new ArgumentException("Secret name must be a single safe path segment.", nameof(name));
        var full = Path.GetFullPath(Path.Combine(root, name));
        if (!full.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new UnauthorizedAccessException();
        return File.Exists(full) ? (await File.ReadAllTextAsync(full, cancellationToken)).TrimEnd('\r', '\n') : null;
    }
}

public static class SecretRedactor
{
    private static readonly string[] Sensitive =
    [
        "password", "passwd", "secret", "token", "privatekey", "private_key",
        "connectionstring", "connection_string", "apikey", "api_key", "authorization",
        "cookie", "credential", "clientsecret", "client_secret", "bearer"
    ];

    public static bool IsSensitiveKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && Sensitive.Any(s => key.Contains(s, StringComparison.OrdinalIgnoreCase));

    public static bool LooksSensitive(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Sensitive.Any(s => value.Contains(s, StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyDictionary<string, string?> Redact(IEnumerable<KeyValuePair<string, string?>> values) =>
        values.ToDictionary(
            x => x.Key,
            x => IsSensitiveKey(x.Key) ? "[REDACTED]" : x.Value,
            StringComparer.OrdinalIgnoreCase);
}
