using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Deployment;

namespace EdgeGateway.Host.Field;

public sealed record FieldCertificateInfo(
    string FingerprintSha256,
    string Thumbprint,
    string Subject,
    string Issuer,
    DateTimeOffset NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    string Store,
    string ExpiryStatus,
    int DaysRemaining);

public sealed record SecretPosture(
    bool JwtSecretConfigured,
    bool EncryptionKeyConfigured,
    bool MqttCredentialProvisioned,
    int DataRoutesRequiringPasswords,
    int DataRoutesMissingPasswords,
    int InsecureEnabledMqttRoutes,
    int DataRoutesMissingClientCertificatePasswords,
    bool ConfigurationSigningPrivateKeyExternallyManaged);

public sealed record FieldSecuritySnapshot(
    DateTimeOffset GeneratedAtUtc,
    bool Ready,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<FieldCertificateInfo> OpcUaCertificates,
    IReadOnlyList<ConfigurationTrustedKeyInfo> ConfigurationPackageTrustedKeys,
    SecretPosture Secrets,
    int SecureOpcUaConnections,
    int InsecureOpcUaConnections,
    bool AcceptUntrustedCertificatesConfigured);

public sealed class TrustPublicKeyRequest
{
    public string PublicKeyPem { get; set; } = string.Empty;
    public string? Label { get; set; }
}

public sealed class FieldSecurityService(
    IConfiguration configuration,
    RuntimeConfig runtime,
    IAdapterInstanceRepository adapters,
    IDataRouteRepository dataRoutes,
    ConfigurationPackageTrustStore packageTrust,
    ILogger<FieldSecurityService> logger)
{
    private static string PkiRoot => Path.Combine(GatewayPaths.CertificatesDirectory, "opcua");

    public async Task<FieldSecuritySnapshot> SnapshotAsync(CancellationToken ct = default)
    {
        var certificates = EnumerateCertificates();
        var adapterRecords = await adapters.GetAllAsync(ct);
        var opc = adapterRecords.Where(x => x.Enabled && string.Equals(x.Protocol, "OpcUa", StringComparison.OrdinalIgnoreCase)).ToList();
        var secure = opc.Count(x => !string.IsNullOrWhiteSpace(x.SecurityPolicy)
                                    && !string.Equals(x.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase));
        var insecure = opc.Count - secure;
        var acceptUntrusted = bool.TryParse(configuration["OpcUa:AcceptUntrustedCertificates"], out var parsed) && parsed;
        var requireSecure = bool.TryParse(configuration["Security:RequireSecureOpcUa"], out var require) && require;

        var routes = await dataRoutes.ListAsync(ct);
        var requiringPassword = routes.Count(x => !string.IsNullOrWhiteSpace(x.Username));
        var missingPassword = routes.Count(x => x.Enabled && !string.IsNullOrWhiteSpace(x.Username) && !x.HasPassword);
        var insecureMqttRoutes = routes.Count(x => x.Enabled && x.Type != EdgeGateway.Core.Models.DataRouteType.HttpStoreAndForward && !x.UseTls);
        var missingClientCertificatePassword = routes.Count(x => x.Enabled && !string.IsNullOrWhiteSpace(x.ClientCertificatePath)
            && !x.HasClientCertificatePassword);
        var blockers = new List<string>();
        var warnings = new List<string>();
        var trusted = certificates.Where(x => x.Store == "trusted").ToList();

        if (certificates.Any(x => x.Store == "trusted" && x.ExpiryStatus == "Expired"))
            blockers.Add("At least one trusted OPC UA certificate is expired.");
        if (certificates.Any(x => x.Store == "trusted" && x.ExpiryStatus == "Expiring"))
            warnings.Add("At least one trusted OPC UA certificate expires within 30 days.");
        if (secure > 0 && trusted.Count == 0)
            blockers.Add("Secure OPC UA connections are configured but the trusted peer store is empty.");
        if (certificates.Any(x => x.Store == "rejected"))
            warnings.Add("Rejected OPC UA peer certificates await operator review.");
        if (acceptUntrusted)
            warnings.Add("OpcUa:AcceptUntrustedCertificates is configured. Secure connections still fail closed, but insecure development connections may auto-accept peers.");
        if (insecure > 0)
        {
            var message = $"{insecure} enabled OPC UA connection(s) use SecurityPolicy=None.";
            if (requireSecure) blockers.Add(message); else warnings.Add(message);
        }
        if (missingPassword > 0)
            blockers.Add($"{missingPassword} enabled northbound data route(s) require a credential that is not provisioned.");
        if (insecureMqttRoutes > 0)
            blockers.Add($"{insecureMqttRoutes} enabled northbound MQTT/Sparkplug route(s) do not use TLS.");
        if (missingClientCertificatePassword > 0)
            blockers.Add($"{missingClientCertificatePassword} enabled northbound route(s) require a client certificate password that is not provisioned.");

        var secretPosture = new SecretPosture(
            !string.IsNullOrWhiteSpace(configuration["Jwt:Secret"]),
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EDGE_SECRET_KEY")),
            string.IsNullOrWhiteSpace(runtime.MqttUsername) || !string.IsNullOrWhiteSpace(runtime.MqttPassword),
            requiringPassword,
            missingPassword,
            insecureMqttRoutes,
            missingClientCertificatePassword,
            !string.IsNullOrWhiteSpace(configuration["Deployment:ConfigurationPackages:SigningPrivateKeyPemPath"]));
        if (!secretPosture.MqttCredentialProvisioned)
            warnings.Add("MQTT username is configured without a provisioned MQTT password.");

        return new FieldSecuritySnapshot(
            DateTimeOffset.UtcNow,
            blockers.Count == 0,
            blockers,
            warnings,
            certificates,
            packageTrust.ListTrustedKeys(),
            secretPosture,
            secure,
            insecure,
            acceptUntrusted);
    }

    public FieldCertificateInfo TrustOpcUaCertificate(string fingerprint)
    {
        var source = FindCertificate("rejected", fingerprint)
            ?? throw new KeyNotFoundException("Rejected OPC UA certificate was not found.");
        using var cert = source.Certificate;
        if (cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
            throw new InvalidOperationException("An expired OPC UA certificate cannot be trusted.");
        var destination = Path.Combine(PkiRoot, "trusted", NormalizeFingerprint(fingerprint) + ".der");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        WriteCertificateAtomically(destination, cert.Export(X509ContentType.Cert));
        TryDelete(source.Path);
        logger.LogWarning("OPC UA certificate {Fingerprint} was explicitly trusted by an administrator.", fingerprint);
        return ToInfo("trusted", cert);
    }

    public FieldCertificateInfo RejectOpcUaCertificate(string fingerprint)
    {
        var source = FindCertificate("trusted", fingerprint)
            ?? throw new KeyNotFoundException("Trusted OPC UA certificate was not found.");
        using var cert = source.Certificate;
        var destination = Path.Combine(PkiRoot, "rejected", NormalizeFingerprint(fingerprint) + ".der");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        WriteCertificateAtomically(destination, cert.Export(X509ContentType.Cert));
        TryDelete(source.Path);
        logger.LogWarning("OPC UA certificate {Fingerprint} was removed from trust and moved to rejected.", fingerprint);
        return ToInfo("rejected", cert);
    }

    public ConfigurationTrustedKeyInfo TrustConfigurationKey(string pem, string? label) => packageTrust.TrustPublicKey(pem, label);
    public bool RemoveConfigurationKey(string fingerprint) => packageTrust.RemoveManagedTrustedKey(fingerprint);

    private IReadOnlyList<FieldCertificateInfo> EnumerateCertificates()
    {
        var result = new List<FieldCertificateInfo>();
        foreach (var store in new[] { "own", "trusted", "issuers", "rejected" })
        {
            var path = Path.Combine(PkiRoot, store);
            Directory.CreateDirectory(path);
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    using var cert = LoadCertificate(file);
                    if (cert is not null) result.Add(ToInfo(store, cert));
                }
                catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
                { logger.LogDebug(ex, "Ignoring unreadable OPC UA certificate artifact {Path}.", file); }
            }
        }
        return result.GroupBy(x => (x.Store, x.FingerprintSha256))
            .Select(x => x.First())
            .OrderBy(x => x.Store, StringComparer.Ordinal)
            .ThenBy(x => x.Subject, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private (string Path, X509Certificate2 Certificate)? FindCertificate(string store, string fingerprint)
    {
        var normalized = NormalizeFingerprint(fingerprint);
        var root = Path.Combine(PkiRoot, store);
        if (!Directory.Exists(root)) return null;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            try
            {
                var cert = LoadCertificate(file);
                if (cert is null) continue;
                if (string.Equals(Fingerprint(cert), normalized, StringComparison.OrdinalIgnoreCase)) return (file, cert);
                cert.Dispose();
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            { logger.LogDebug(ex, "Ignoring unreadable OPC UA certificate artifact {Path}.", file); }
        }
        return null;
    }

    private static FieldCertificateInfo ToInfo(string store, X509Certificate2 cert)
    {
        var now = DateTimeOffset.UtcNow;
        var notAfter = new DateTimeOffset(cert.NotAfter.ToUniversalTime());
        var days = (int)Math.Floor((notAfter - now).TotalDays);
        var status = notAfter <= now ? "Expired" : notAfter <= now.AddDays(30) ? "Expiring" : "Valid";
        return new FieldCertificateInfo(
            Fingerprint(cert), cert.Thumbprint ?? string.Empty, cert.Subject, cert.Issuer,
            new DateTimeOffset(cert.NotBefore.ToUniversalTime()), notAfter, store, status, days);
    }

    private static X509Certificate2? LoadCertificate(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".pem", StringComparison.OrdinalIgnoreCase))
            return X509Certificate2.CreateFromPemFile(path);
#pragma warning disable SYSLIB0057
        try { return new X509Certificate2(File.ReadAllBytes(path)); }
#pragma warning restore SYSLIB0057
        catch (CryptographicException) { return null; }
    }

    private static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData));
    private static string NormalizeFingerprint(string value)
    {
        var normalized = (value ?? string.Empty).Replace(":", string.Empty, StringComparison.Ordinal).Trim().ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 certificate fingerprint is required.", nameof(value));
        return normalized;
    }
    private static void WriteCertificateAtomically(string destination, byte[] bytes)
    {
        var temp = destination + ".tmp." + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(temp, bytes);
        using (var stream = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) stream.Flush(true);
        File.Move(temp, destination, true);
    }
    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }
}

public static class FieldSecurityEndpoints
{
    public static void MapFieldSecurityApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/security/trust").RequireAuthorization(RbacPolicies.RequireAdmin);
        group.MapGet("/", async (FieldSecurityService service, CancellationToken ct) => Results.Ok(await service.SnapshotAsync(ct)));
        group.MapPost("/opcua/{fingerprint}/trust", (string fingerprint, FieldSecurityService service) => Execute(() => service.TrustOpcUaCertificate(fingerprint)));
        group.MapPost("/opcua/{fingerprint}/reject", (string fingerprint, FieldSecurityService service) => Execute(() => service.RejectOpcUaCertificate(fingerprint)));
        group.MapPost("/configuration-keys", (TrustPublicKeyRequest request, FieldSecurityService service) =>
            Execute(() => service.TrustConfigurationKey(request.PublicKeyPem, request.Label)));
        group.MapDelete("/configuration-keys/{fingerprint}", (string fingerprint, FieldSecurityService service) =>
        {
            try { return service.RemoveConfigurationKey(fingerprint) ? Results.NoContent() : Results.NotFound(); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            { return Results.Conflict(new ErrorResponse { Error = ex.Message }); }
        });
    }

    private static IResult Execute<T>(Func<T> action)
    {
        try { return Results.Ok(action()); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new ErrorResponse { Error = ex.Message }); }
        catch (ArgumentException ex) { return Results.BadRequest(new ErrorResponse { Error = ex.Message }); }
        catch (Exception ex) when (ex is InvalidOperationException or CryptographicException or IOException)
        { return Results.Conflict(new ErrorResponse { Error = ex.Message }); }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FieldCertificateInfo))]
[JsonSerializable(typeof(List<FieldCertificateInfo>))]
[JsonSerializable(typeof(SecretPosture))]
[JsonSerializable(typeof(FieldSecuritySnapshot))]
[JsonSerializable(typeof(ConfigurationTrustedKeyInfo))]
[JsonSerializable(typeof(List<ConfigurationTrustedKeyInfo>))]
[JsonSerializable(typeof(TrustPublicKeyRequest))]
internal sealed partial class FieldSecurityJsonContext : JsonSerializerContext;
