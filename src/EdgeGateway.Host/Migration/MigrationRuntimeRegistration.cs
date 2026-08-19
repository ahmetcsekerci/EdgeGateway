using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Migration;

public static class MigrationRuntimeRegistration
{
    public static IServiceCollection AddMigrationRuntime(this IServiceCollection services)
    {
        services.AddSingleton<IMigrationRepository, SqliteMigrationRepository>();
        services.AddSingleton<BrownfieldMigrationService>();
        services.AddSingleton<CutoverRepository>();
        services.AddSingleton<CutoverOrchestrator>();
        services.AddSingleton<CommissioningRepository>();
        services.AddSingleton<CommissioningOrchestrator>();
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, MigrationJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, CutoverApiJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, CommissioningApiJsonContext.Default);
        });
        services.AddHostedService<MigrationSchemaHostedService>();
        return services;
    }

    public static WebApplication MapMigrationRuntime(this WebApplication app)
    {
        app.MapMigrationApi();
        app.MapCutoverApi();
        app.MapCommissioningApi();
        return app;
    }
}
