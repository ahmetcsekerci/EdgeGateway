using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Analytics;

public static class ReliabilityRuntimeRegistration
{
    public static IServiceCollection AddReliabilityRuntime(this IServiceCollection services)
    {
        services.AddSingleton<ReliabilityService>();
        services.Configure<JsonOptions>(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ReliabilityJsonContext.Default));
        return services;
    }

    public static WebApplication MapReliabilityRuntime(this WebApplication app)
    {
        app.MapReliabilityEndpoints();
        return app;
    }
}
