using EdgeGateway.Host.Deployment;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class ProductionSecurityHardeningTests
{
    [Fact]
    public void Production_accepts_explicit_strong_configuration()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Secret"] = "0123456789abcdef0123456789abcdef0123456789abcdef",
            ["Jwt:Username"] = "field-admin",
            ["Jwt:Password"] = "A-Strong-Field-Password-2026!",
            ["OpcUa:AcceptUntrustedCertificates"] = "false",
            ["MQTT:UseTls"] = "true",
            ["MQTT:CheckCertificateRevocation"] = "true",
            ["Ingress:RequireHttps"] = "true",
            ["ForwardedHeaders:KnownProxies"] = "172.31.237.10",
            ["Cors:AllowedOrigins:0"] = "https://ops.example.test"
        });

        ProductionSecurityHardening.Validate(configuration, Environment(Environments.Production));
        ProductionSecurityHardening.ValidateRuntime(new EdgeGateway.Host.Config.RuntimeConfig
        {
            MqttUseTls = true,
            MqttCheckCertificateRevocation = true
        }, Environment(Environments.Production));
    }

    [Fact]
    public void Production_rejects_missing_or_weak_credentials()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Secret"] = ProductionSecurityHardening.DefaultJwtSecret,
            ["Jwt:Username"] = "",
            ["Jwt:Password"] = "admin"
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecurityHardening.Validate(configuration, Environment(Environments.Production)));

        Assert.Contains("Jwt:Secret", error.Message, StringComparison.Ordinal);
        Assert.Contains("Jwt:Username", error.Message, StringComparison.Ordinal);
        Assert.Contains("Jwt:Password", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_rejects_untrusted_opcua_and_loopback_cors()
    {
        var configuration = ValidProductionConfiguration(new Dictionary<string, string?>
        {
            ["OpcUa:AcceptUntrustedCertificates"] = "true",
            ["Cors:AllowedOrigins:0"] = "http://localhost:5173"
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecurityHardening.Validate(configuration, Environment(Environments.Production)));

        Assert.Contains("AcceptUntrustedCertificates", error.Message, StringComparison.Ordinal);
        Assert.Contains("HTTPS", error.Message, StringComparison.Ordinal);
        Assert.Contains("loopback", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Production_rejects_plaintext_mqtt_or_disabled_revocation_checks()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecurityHardening.ValidateRuntime(new EdgeGateway.Host.Config.RuntimeConfig
            {
                MqttUseTls = false,
                MqttCheckCertificateRevocation = false
            }, Environment(Environments.Production)));

        Assert.Contains("MQTT:UseTls", error.Message, StringComparison.Ordinal);
        Assert.Contains("MQTT:CheckCertificateRevocation", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_rejects_plaintext_ingress_or_missing_exact_proxy()
    {
        var configuration = ValidProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ingress:RequireHttps"] = "false",
            ["ForwardedHeaders:KnownProxies"] = ""
        });
        var error = Assert.Throws<InvalidOperationException>(() =>
            ProductionSecurityHardening.Validate(configuration, Environment(Environments.Production)));
        Assert.Contains("Ingress:RequireHttps", error.Message, StringComparison.Ordinal);
        Assert.Contains("KnownProxies", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_keeps_local_configuration_ergonomics()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Jwt:Secret"] = "",
            ["Jwt:Username"] = "",
            ["Jwt:Password"] = "",
            ["OpcUa:AcceptUntrustedCertificates"] = "true",
            ["Cors:AllowedOrigins:0"] = "http://localhost:5173"
        });

        ProductionSecurityHardening.Validate(configuration, Environment(Environments.Development));
    }

    [Fact]
    public void Production_replaces_development_cors_policy()
    {
        var configuration = ValidProductionConfiguration(new Dictionary<string, string?>
        {
            ["Cors:AllowedOrigins:0"] = "https://operator.example.test"
        });
        var services = new ServiceCollection();
        services.AddCors(options => options.AddDefaultPolicy(policy =>
            policy.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

        ProductionSecurityHardening.Apply(services, configuration, Environment(Environments.Production));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<CorsOptions>>().Value;
        var policy = options.GetPolicy(options.DefaultPolicyName);

        Assert.NotNull(policy);
        Assert.DoesNotContain("http://localhost:5173", policy!.Origins, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("https://operator.example.test", policy.Origins, StringComparer.OrdinalIgnoreCase);
    }

    private static IConfiguration ValidProductionConfiguration(IReadOnlyDictionary<string, string?> overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["Jwt:Secret"] = "0123456789abcdef0123456789abcdef0123456789abcdef",
            ["Jwt:Username"] = "field-admin",
            ["Jwt:Password"] = "A-Strong-Field-Password-2026!",
            ["OpcUa:AcceptUntrustedCertificates"] = "false"
            , ["MQTT:UseTls"] = "true"
            , ["MQTT:CheckCertificateRevocation"] = "true"
            , ["Ingress:RequireHttps"] = "true"
            , ["ForwardedHeaders:KnownProxies"] = "172.31.237.10"
        };
        foreach (var item in overrides) values[item.Key] = item.Value;
        return Configuration(values);
    }

    private static IConfiguration Configuration(IEnumerable<KeyValuePair<string, string?>> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static IHostEnvironment Environment(string name) => new TestHostEnvironment { EnvironmentName = name };

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "EdgeGateway.Tests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
