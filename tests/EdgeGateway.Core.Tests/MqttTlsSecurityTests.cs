using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Config;

namespace EdgeGateway.Core.Tests;

public sealed class MqttTlsSecurityTests
{
    [Fact]
    public void Runtime_validation_rejects_certificate_configuration_without_tls()
    {
        var config = ValidConfig();
        config.MqttCaCertificatePath = "/certs/ca.pem";

        Assert.Contains("requires TLS", RuntimeConfigValidator.GetValidationError(config), StringComparison.Ordinal);
    }

    [Fact]
    public void Broker_validation_accepts_a_leaf_signed_by_the_configured_private_ca()
    {
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=EdgeGateway Test Root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootRequest.PublicKey, false));
        using var root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(2));

        using var leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest("CN=broker.internal", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var serial = RandomNumberGenerator.GetBytes(16);
        using var leaf = leafRequest.Create(root, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1), serial);

        Assert.True(MqttTestAdapter.ValidateBrokerCertificate(leaf, SslPolicyErrors.None, root, checkRevocation: false));
        Assert.False(MqttTestAdapter.ValidateBrokerCertificate(leaf, SslPolicyErrors.RemoteCertificateNameMismatch, root, checkRevocation: false));
    }

    [Fact]
    public void Broker_validation_rejects_wrong_ca_and_hostname()
    {
        using var trustedKey = RSA.Create(2048);
        var trustedRequest = new CertificateRequest("CN=Trusted Root", trustedKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        trustedRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var trusted = trustedRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
        using var rogueKey = RSA.Create(2048);
        var rogueRequest = new CertificateRequest("CN=Rogue Root", rogueKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rogueRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var rogue = rogueRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
        using var leafKey = RSA.Create(2048);
        var leafRequest = new CertificateRequest("CN=broker.internal", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        using var leaf = leafRequest.Create(rogue, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1), RandomNumberGenerator.GetBytes(16));

        Assert.False(MqttTestAdapter.ValidateBrokerCertificate(leaf, SslPolicyErrors.None, trusted, checkRevocation: false));
        Assert.False(MqttTestAdapter.ValidateBrokerCertificate(leaf, SslPolicyErrors.RemoteCertificateNameMismatch, rogue, checkRevocation: false));
    }

    private static RuntimeConfig ValidConfig() => new()
    {
        MqttHost = "broker.internal",
        MqttPort = 8883,
        MqttTopic = "factory/#",
        PurgeCheckInterval = "00:10:00",
        PurgeDiskPath = "/data",
        PurgeMaxAgeDays = 30,
        ModbusHost = "plc.internal",
        ModbusPort = 502,
        ModbusPollIntervalMs = 1000,
        OpcUaEndpoint = "opc.tcp://opc.internal:4840",
        OpcUaSecurityPolicy = "Basic256Sha256",
        OpcUaAuthMode = "Certificate",
        ApprovalStructure = "RoleBased"
    };
}
