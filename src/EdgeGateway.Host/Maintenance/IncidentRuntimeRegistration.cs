using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Maintenance;

/// <summary>
/// Registers the P16 incident boundary without coupling the alarm data-plane module
/// to the maintenance intelligence-plane module. Correlation consumes persisted
/// canonical alarm events and therefore survives restart and HA takeover.
/// </summary>
public static class IncidentRuntimeRegistration
{
    public static IServiceCollection AddIncidentRuntime(this IServiceCollection services)
    {
        services.AddSingleton<IIncidentRepository, SqliteIncidentRepository>();
        services.AddSingleton<IncidentService>();
        services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, IncidentJsonContext.Default));
        services.AddHostedService<IncidentSchemaHostedService>();
        services.AddHostedService<IncidentCorrelationWorker>();
        return services;
    }

    public static WebApplication MapIncidentRuntime(this WebApplication app)
    {
        app.MapIncidentApi();
        return app;
    }
}
