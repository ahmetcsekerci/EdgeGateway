using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Tests;

public sealed class P21ConfigurationPackageTests
{
    [Fact]
    public void Signed_package_passes_and_target_mismatch_fails_closed()
    {
        using var rsa = RSA.Create();
        var signer = new RsaConfigurationPackageSigner(rsa);
        var verifier = new RsaConfigurationSignatureVerifier(rsa);
        var package = ConfigurationPackageFactory.CreateSigned(
            "p",
            "1",
            new ConfigurationTarget("gw", "site", "1.0", 1, 2),
            "{}",
            signer);

        Assert.True(ConfigurationPackagePolicy.Preflight(package, verifier, "gw", "site", new Version(1, 0), 1).Accepted);
        Assert.False(ConfigurationPackagePolicy.Preflight(package, verifier, "other", "site", new Version(1, 0), 1).Accepted);
    }

    [Fact]
    public void Tampered_payload_and_malformed_crypto_are_rejected_without_throwing()
    {
        using var rsa = RSA.Create();
        var signer = new RsaConfigurationPackageSigner(rsa);
        var verifier = new RsaConfigurationSignatureVerifier(rsa);
        var valid = ConfigurationPackageFactory.CreateSigned(
            "p",
            "1",
            new ConfigurationTarget("*", "*", "1.0", 1, 1),
            "{\"safe\":true}",
            signer);

        var tampered = valid with { ConfigurationJson = "{\"safe\":false}" };
        var badHash = valid with { ConfigurationSha256 = "not-hex" };
        var badSignature = valid with { Signature = "not-base64" };

        var tamperedResult = ConfigurationPackagePolicy.Preflight(tampered, verifier, "gw", "site", new Version(1, 0), 1);
        var hashResult = ConfigurationPackagePolicy.Preflight(badHash, verifier, "gw", "site", new Version(1, 0), 1);
        var signatureResult = ConfigurationPackagePolicy.Preflight(badSignature, verifier, "gw", "site", new Version(1, 0), 1);

        Assert.False(tamperedResult.Accepted);
        Assert.Contains("Configuration hash mismatch.", tamperedResult.Errors);
        Assert.False(hashResult.Accepted);
        Assert.Contains("Configuration hash is malformed.", hashResult.Errors);
        Assert.False(signatureResult.Accepted);
        Assert.Contains("Package signature is invalid.", signatureResult.Errors);
    }

    [Fact]
    public void Invalid_version_and_schema_range_are_operator_visible_rejections()
    {
        using var rsa = RSA.Create();
        var package = ConfigurationPackageFactory.CreateSigned(
            "p",
            "1",
            new ConfigurationTarget("*", "*", "not-a-version", 5, 2),
            "{}",
            new RsaConfigurationPackageSigner(rsa));

        var result = ConfigurationPackagePolicy.Preflight(
            package,
            new RsaConfigurationSignatureVerifier(rsa),
            "gw",
            "site",
            new Version(1, 0),
            1);

        Assert.False(result.Accepted);
        Assert.Contains("Package schema range is invalid.", result.Errors);
        Assert.Contains("Minimum software version is invalid.", result.Errors);
    }

    [Fact]
    public void Portable_data_route_never_contains_password_material()
    {
        var runtime = new DataRoute
        {
            Id = "route-1",
            Name = "MES upload",
            Type = DataRouteType.HttpStoreAndForward,
            Enabled = true,
            Destination = "https://mes.invalid/api",
            Username = "edge-user",
            Password = "do-not-export-this",
            TagIds = ["line.speed"],
        };

        var portable = PortableDataRoute.FromRuntime(runtime);
        var restored = portable.ToRuntime("target-secret");

        Assert.True(portable.RequiresPassword);
        Assert.Equal("target-secret", restored.Password);
        Assert.DoesNotContain("Password", portable.GetType().GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Portable_document_fails_on_dangling_connection_and_route_tag_references()
    {
        var document = new PortableConfigurationDocument
        {
            Connections = [new AdapterInstanceRecord { Id = "plc-1", Name = "PLC", Protocol = "ModbusTcp" }],
            Tags = [new TagDefinition { TagId = "line.speed", AdapterInstance = "missing-plc" }],
            DataRoutes = [new PortableDataRoute { Id = "route-1", TagIds = ["missing.tag"] }],
        };

        var errors = PortableConfigurationPolicy.Validate(document);

        Assert.Contains(errors, error => error.Contains("missing connection", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("missing tag", StringComparison.Ordinal));
    }
}
