using EdgeGateway.Host.Config;

namespace EdgeGateway.Core.Tests;

public sealed class RuntimeConfigStoreSecurityTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "edge-runtime-config-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void DemoMode_RoundTripsAcrossRestart_AndIsPreservedByConfigCopies()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "demo.json");
        var config = new RuntimeConfig { DemoMode = true };
        RuntimeConfigStore.SaveToPath(config, path);
        var loaded = RuntimeConfigStore.LoadFromPath(path);
        Assert.True(loaded.DemoMode);
        Assert.True(EdgeGateway.Host.Api.ApiEndpoints.ToSafeConfig(loaded).DemoMode);
        var copy = new RuntimeConfig();
        RuntimeConfigStore.CopyFrom(copy, loaded);
        Assert.True(copy.DemoMode);

        // Other settings screens and older clients cannot reset the local toggle
        // through a full config update that does not include this preference.
        Assert.True(EdgeGateway.Host.Api.ApiEndpoints.TryCreateRuntimeConfigUpdate(
            copy, new RuntimeConfig(), out var candidate, out _));
        Assert.True(candidate.DemoMode);

        loaded.DemoMode = false;
        RuntimeConfigStore.SaveToPath(loaded, path);
        Assert.False(RuntimeConfigStore.LoadFromPath(path).DemoMode);
    }

    [Fact]
    public void Save_EncryptsMqttPasswordAtRest_AndLoadRestoresIt()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "config.json");
        var config = new RuntimeConfig
        {
            MqttHost = "broker.internal",
            MqttUsername = "edge-user",
            MqttPassword = "mqtt-secret-value",
            MqttClientCertificatePassword = "client-certificate-secret",
        };

        RuntimeConfigStore.SaveToPath(config, path);

        var persisted = File.ReadAllText(path);
        Assert.DoesNotContain("mqtt-secret-value", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("client-certificate-secret", persisted, StringComparison.Ordinal);
        Assert.Contains("aesgcm:", persisted, StringComparison.Ordinal);
        Assert.Equal("mqtt-secret-value", RuntimeConfigStore.LoadFromPath(path).MqttPassword);
        Assert.Equal("client-certificate-secret", RuntimeConfigStore.LoadFromPath(path).MqttClientCertificatePassword);
        Assert.Equal("mqtt-secret-value", config.MqttPassword);
    }

    [Fact]
    public void Load_AcceptsLegacyPlaintextPassword_ForMigrationCompatibility()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "legacy.json");
        File.WriteAllText(path, "{\"MqttPassword\":\"legacy-secret\",\"MqttHost\":\"broker\"}");

        var loaded = RuntimeConfigStore.LoadFromPath(path);

        Assert.Equal("legacy-secret", loaded.MqttPassword);
        RuntimeConfigStore.SaveToPath(loaded, path);
        Assert.DoesNotContain("legacy-secret", File.ReadAllText(path), StringComparison.Ordinal);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
