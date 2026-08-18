using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Deployment;

public static class ConfigurationPackageRuntimeExtensions
{
    public static IServiceCollection AddConfigurationPackageRuntime(this IServiceCollection services)
    {
        services.AddSingleton<ConfigurationPackageTrustStore>();
        services.AddSingleton<ConfigurationPackageService>();
        services.Configure<JsonOptions>(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ConfigurationPackageJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ConfigurationPackageApiJsonContext.Default);
        });
        return services;
    }

    public static WebApplication MapConfigurationPackageRuntime(this WebApplication app)
    {
        app.MapConfigurationPackageEndpoints();
        return app;
    }
}
