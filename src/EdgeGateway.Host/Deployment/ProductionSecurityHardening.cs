using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using EdgeGateway.Core.Security;
using EdgeGateway.Host.Config;

namespace EdgeGateway.Host.Deployment;

/// <summary>
/// Cross-cutting production security invariants that must be evaluated before the
/// gateway starts accepting OT traffic. Development and Testing keep their local
/// ergonomics; Production fails closed on ambiguous credentials or trust settings.
/// </summary>
public static class ProductionSecurityHardening
{
    public const string DefaultJwtSecret = "EdgeGateway-DefaultSecret-ChangeMe!";

    private static readonly HashSet<string> CommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "admin", "administrator", "password", "password123", "changeme",
        "edgegateway", "edgegateway123", "letmein", "welcome"
    };

    public static void Apply(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        Validate(configuration, environment);

        // Program.cs registers the convenient localhost CORS policy first. Replace
        // that policy after all normal options configuration when running in
        // Production, so a development origin can never leak into a field image.
        if (environment.IsProduction())
        {
            var allowedOrigins = ReadAllowedOrigins(configuration);
            services.PostConfigure<CorsOptions>(options =>
            {
                options.AddDefaultPolicy(policy => ConfigureProductionCors(policy, allowedOrigins));
            });
        }
    }

    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.IsProduction()) return;

        var errors = new List<string>();
        var jwtSecret = configuration["Jwt:Secret"]?.Trim();
        var jwtUsername = configuration["Jwt:Username"]?.Trim();
        var jwtPassword = configuration["Jwt:Password"];

        if (string.IsNullOrWhiteSpace(jwtSecret)
            || string.Equals(jwtSecret, DefaultJwtSecret, StringComparison.Ordinal)
            || jwtSecret.Length < 32)
        {
            errors.Add("Jwt:Secret must be an explicit, non-default value of at least 32 characters.");
        }

        if (string.IsNullOrWhiteSpace(jwtUsername))
            errors.Add("Jwt:Username must be explicitly configured in Production.");

        if (!PasswordPolicy.IsValidNewPassword(jwtPassword))
        {
            errors.Add($"Jwt:Password must contain between {PasswordPolicy.MinimumLength} and {PasswordPolicy.MaximumLength} characters in Production.");
        }
        else
        {
            if (CommonPasswords.Contains(jwtPassword!.Trim()))
                errors.Add("Jwt:Password is a known default/common password and is not allowed in Production.");
            if (!string.IsNullOrWhiteSpace(jwtUsername)
                && string.Equals(jwtPassword, jwtUsername, StringComparison.OrdinalIgnoreCase))
                errors.Add("Jwt:Password must not be the same as Jwt:Username.");
        }

        if (configuration.GetValue<bool>("StabilityTesting:Enabled"))
            errors.Add("StabilityTesting cannot be enabled in Production.");

        if (configuration.GetValue<bool>("OpcUa:AcceptUntrustedCertificates"))
            errors.Add("OpcUa:AcceptUntrustedCertificates must be false in Production.");

        if (!configuration.GetValue<bool>("Ingress:RequireHttps"))
            errors.Add("Ingress:RequireHttps must be true in Production.");

        var knownProxies = (configuration["ForwardedHeaders:KnownProxies"] ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (knownProxies.Length == 0)
            errors.Add("ForwardedHeaders:KnownProxies must contain the exact production ingress proxy address.");

        var origins = ReadAllowedOrigins(configuration);
        foreach (var origin in origins)
        {
            if (origin == "*")
            {
                errors.Add("Cors:AllowedOrigins cannot contain '*'.");
                continue;
            }

            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            {
                errors.Add($"Cors:AllowedOrigins contains an invalid absolute origin: '{origin}'.");
                continue;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                errors.Add($"Production cross-origin access must use HTTPS: '{origin}'.");

            if (uri.IsLoopback)
                errors.Add($"Production CORS cannot trust a loopback origin: '{origin}'.");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Production security validation failed:\n - " + string.Join("\n - ", errors));
        }
    }

    public static void ValidateRuntime(RuntimeConfig runtime, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(environment);
        if (!environment.IsProduction()) return;

        var errors = new List<string>();
        if (!runtime.MqttUseTls) errors.Add("MQTT:UseTls must be true in Production.");
        if (!runtime.MqttCheckCertificateRevocation)
            errors.Add("MQTT:CheckCertificateRevocation must be true in Production.");
        var runtimeError = RuntimeConfigValidator.GetValidationError(runtime);
        if (runtimeError is not null) errors.Add(runtimeError);
        if (errors.Count > 0)
            throw new InvalidOperationException(
                "Production runtime security validation failed:\n - " + string.Join("\n - ", errors));
    }

    public static string[] ReadAllowedOrigins(IConfiguration configuration)
    {
        var sectionValues = configuration.GetSection("Cors:AllowedOrigins")
            .GetChildren()
            .Select(x => x.Value?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .ToArray();

        if (sectionValues.Length > 0) return sectionValues.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var scalar = configuration["Cors:AllowedOrigins"];
        if (string.IsNullOrWhiteSpace(scalar)) return [];

        return scalar.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void ConfigureProductionCors(CorsPolicyBuilder policy, IReadOnlyCollection<string> allowedOrigins)
    {
        if (allowedOrigins.Count == 0)
        {
            // Same-origin UI/API traffic does not need CORS. With no explicit field
            // origins configured, deny every cross-origin browser request.
            policy.SetIsOriginAllowed(_ => false);
        }
        else
        {
            policy.WithOrigins(allowedOrigins.ToArray());
        }

        policy.AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    }
}
