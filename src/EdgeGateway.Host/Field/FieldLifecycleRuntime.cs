using EdgeGateway.Host.Testing;
using Microsoft.AspNetCore.Http.Json;

namespace EdgeGateway.Host.Field;

/// <summary>
/// Productization boundary for field-only readiness capabilities. Configuration-package
/// deployment and Migration/Commissioning/Cutover remain owned by ModuleCatalog's
/// canonical global runtime wiring; this extension adds only the security, retirement
/// and passive field-hardening layer so services/routes are never registered twice.
/// </summary>
public static class FieldLifecycleRuntime
{
    public static IServiceCollection AddFieldLifecycleRuntime(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddSingleton<FieldSecurityService>();
        services.AddSingleton<ManualRetirementService>();
        services.AddSingleton<FieldRuntimeGuardState>();
        services.AddSingleton<FieldHardeningService>();
        services.AddHostedService<FieldRuntimeEvidenceHostedService>();

        var capacityTestingEnabled = environment.IsEnvironment("Testing")
            && configuration.GetValue<bool>("StabilityTesting:Enabled");
        if (capacityTestingEnabled)
            services.AddSingleton<CapacityTestData>();

        services.Configure<JsonOptions>(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, FieldSecurityJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, ManualRetirementJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, FieldHardeningJsonContext.Default);
            if (capacityTestingEnabled)
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, CapacityTestingJsonContext.Default);
        });
        return services;
    }

    public static WebApplication MapFieldLifecycleRuntime(this WebApplication app)
    {
        app.MapFieldSecurityApi();
        app.MapManualRetirementApi();
        app.MapFieldHardeningApi();
        app.MapCapacityTestingApi();
        return app;
    }
}
