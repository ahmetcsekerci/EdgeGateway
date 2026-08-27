using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Client;

namespace EdgeGateway.Host.Connectivity;

internal static class MqttTlsSecurity
{
    public static void Configure(
        MqttClientOptionsBuilder builder,
        string brokerHost,
        string? caCertificatePath,
        string? clientCertificatePath,
        string? clientCertificatePassword,
        string? tlsTargetHost,
        bool checkCertificateRevocation)
    {
        var trustChain = LoadCertificate(caCertificatePath, null, false, "CA");
        var clientCertificate = LoadCertificate(clientCertificatePath, clientCertificatePassword, true, "client");
        builder.WithTlsOptions(tls =>
        {
            tls.UseTls();
            tls.WithSslProtocols(SslProtocols.Tls12 | SslProtocols.Tls13);
            tls.WithTargetHost(string.IsNullOrWhiteSpace(tlsTargetHost) ? brokerHost : tlsTargetHost);
            tls.WithCertificateValidationHandler(args => ValidateBrokerCertificate(
                args.Certificate, args.SslPolicyErrors, trustChain, checkCertificateRevocation));
            if (trustChain is not null) tls.WithTrustChain(new X509Certificate2Collection(trustChain));
            if (clientCertificate is not null) tls.WithClientCertificates([clientCertificate]);
        });
    }

    internal static bool ValidateBrokerCertificate(X509Certificate? certificate, SslPolicyErrors policyErrors,
        X509Certificate2? customRoot, bool checkRevocation)
    {
        if (certificate is null || policyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)
            || policyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)) return false;
        try
        {
            using var leaf = new X509Certificate2(certificate);
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = checkRevocation ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
            chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
            chain.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(5);
            if (customRoot is not null)
            {
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(customRoot);
            }
            return chain.Build(leaf);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    private static X509Certificate2? LoadCertificate(string? path, string? password, bool requirePrivateKey, string purpose)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) throw new InvalidDataException($"MQTT TLS {purpose} certificate does not exist: {fullPath}");
        var certificate = new X509Certificate2(fullPath, password,
            X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        if (DateTimeOffset.UtcNow < certificate.NotBefore.ToUniversalTime()
            || DateTimeOffset.UtcNow > certificate.NotAfter.ToUniversalTime())
            throw new InvalidDataException($"MQTT TLS {purpose} certificate is not currently valid.");
        if (requirePrivateKey && !certificate.HasPrivateKey)
            throw new InvalidDataException("MQTT TLS client certificate must include a private key.");
        return certificate;
    }
}
