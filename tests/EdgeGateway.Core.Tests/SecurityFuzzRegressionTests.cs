using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Host.Deployment;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Core.Tests;

public sealed class SecurityFuzzRegressionTests
{
    [Fact]
    public void Malformed_configuration_envelopes_are_bounded_and_rejected_without_parser_escape()
    {
        using var rsa = RSA.Create(2048);
        var verifier = new RsaConfigurationSignatureVerifier(rsa);
        var valid = ConfigurationPackageFactory.CreateSigned(
            "package", "1.0.0", new ConfigurationTarget("gateway", "site", "1.0", 1, 1),
            "{\"tags\":[]}", new RsaConfigurationPackageSigner(rsa));
        var random = new Random(1919);

        for (var iteration = 0; iteration < 128; iteration++)
        {
            var bytes = new byte[random.Next(1, 2048)];
            random.NextBytes(bytes);
            var noise = Convert.ToBase64String(bytes);
            var candidate = (iteration % 5) switch
            {
                0 => valid with { Signature = noise },
                1 => valid with { ConfigurationSha256 = noise },
                2 => valid with { ConfigurationJson = noise },
                3 => valid with { PackageId = new string('p', 129) },
                _ => valid with { Target = valid.Target with { MinimumSoftwareVersion = noise } },
            };

            var result = ConfigurationPackagePolicy.Preflight(
                candidate, verifier, "gateway", "site", new Version(1, 0), 1);

            Assert.False(result.Accepted);
            Assert.NotEmpty(result.Errors);
        }
    }

    [Fact]
    public void Oversized_configuration_payload_is_rejected_before_signature_acceptance()
    {
        using var rsa = RSA.Create(2048);
        var oversized = new string('x', ConfigurationPackagePolicy.MaximumConfigurationBytes + 1);
        var package = ConfigurationPackageFactory.CreateSigned(
            "package", "1.0.0", new ConfigurationTarget("*", "*", "1.0", 1, 1),
            oversized, new RsaConfigurationPackageSigner(rsa));

        var result = ConfigurationPackagePolicy.Preflight(
            package, new RsaConfigurationSignatureVerifier(rsa), "gateway", "site", new Version(1, 0), 1);

        Assert.False(result.Accepted);
        Assert.Contains(result.Errors, error => error.Contains("exceeds", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Malformed_and_oversized_backup_metadata_fail_closed_without_touching_database()
    {
        var root = Path.Combine(Path.GetTempPath(), "edge-backup-fuzz-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var backup = Path.Combine(root, "backup.db");
            using (var connection = new SqliteConnection($"Data Source={backup};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE probe(value TEXT); INSERT INTO probe VALUES('unchanged');";
                command.ExecuteNonQuery();
            }
            var metadata = BackupArtifactIntegrity.MetadataPath(backup);
            var random = new Random(4242);
            for (var iteration = 0; iteration < 64; iteration++)
            {
                var bytes = new byte[random.Next(1, 4096)];
                random.NextBytes(bytes);
                await File.WriteAllBytesAsync(metadata, bytes);
                Assert.False((await BackupArtifactIntegrity.ValidateAsync(backup)).IsValid);
            }
            await File.WriteAllTextAsync(metadata, new string('x', (int)BackupArtifactIntegrity.MaximumMetadataBytes + 1));
            var oversized = await BackupArtifactIntegrity.ValidateAsync(backup);
            Assert.False(oversized.IsValid);
            Assert.Contains("exceeds", oversized.Error, StringComparison.Ordinal);

            using var verify = new SqliteConnection($"Data Source={backup};Mode=ReadOnly;Pooling=False");
            verify.Open();
            using var query = verify.CreateCommand();
            query.CommandText = "SELECT value FROM probe";
            Assert.Equal("unchanged", query.ExecuteScalar());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
