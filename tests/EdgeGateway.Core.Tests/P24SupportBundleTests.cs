using System.IO.Compression;
using EdgeGateway.Core.Diagnostics;

namespace EdgeGateway.Core.Tests;

public sealed class P24SupportBundleTests
{
    [Fact]
    public async Task Bundle_redacts_configuration_sensitive_logs_and_preserves_safe_diagnostics()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "support.zip");
            await SupportBundleGenerator.CreateAsync(
                path,
                new SupportBundleInput(
                    new BuildMetadata("1", "abc", DateTimeOffset.UtcNow, 1),
                    new Dictionary<string, string?>
                    {
                        ["Jwt:Secret"] = "unsafe-secret-value",
                        ["DeepSeek:ApiKey"] = "unsafe-api-value",
                        ["Safe:Mode"] = "production",
                    },
                    [
                        "normal diagnostic line",
                        "Authorization: Bearer unsafe-token-value",
                        "cookie=session-secret",
                    ],
                    new Dictionary<string, string>
                    {
                        ["diagnostics/runtime.json"] = "{\"healthy\":true}",
                    }));

            using var zip = ZipFile.OpenRead(path);
            using var configReader = new StreamReader(zip.GetEntry("configuration-summary.json")!.Open());
            var config = await configReader.ReadToEndAsync();
            Assert.DoesNotContain("unsafe-secret-value", config);
            Assert.DoesNotContain("unsafe-api-value", config);
            Assert.Contains("production", config);

            using var logs = new StreamReader(zip.GetEntry("logs/sanitized.log")!.Open());
            var logText = await logs.ReadToEndAsync();
            Assert.Contains("normal diagnostic line", logText);
            Assert.DoesNotContain("unsafe-token-value", logText);
            Assert.DoesNotContain("session-secret", logText);
            Assert.Contains("[REDACTED SENSITIVE LOG LINE]", logText);

            using var diagnosticReader = new StreamReader(zip.GetEntry("diagnostics/runtime.json")!.Open());
            Assert.Contains("\"healthy\":true", await diagnosticReader.ReadToEndAsync());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task Unsafe_or_non_json_extra_entries_are_rejected()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var build = new BuildMetadata("1", "abc", DateTimeOffset.UtcNow, 1);
            await Assert.ThrowsAsync<InvalidDataException>(() => SupportBundleGenerator.CreateAsync(
                Path.Combine(dir.FullName, "unsafe.zip"),
                new SupportBundleInput(build, [], [], new Dictionary<string, string> { ["../db.json"] = "{}" })));

            await Assert.ThrowsAsync<InvalidDataException>(() => SupportBundleGenerator.CreateAsync(
                Path.Combine(dir.FullName, "invalid-json.zip"),
                new SupportBundleInput(build, [], [], new Dictionary<string, string> { ["diagnostics/data.json"] = "not-json" })));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
