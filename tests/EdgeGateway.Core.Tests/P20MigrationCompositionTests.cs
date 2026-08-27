using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Migration;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Core.Tests;

public sealed class P20MigrationCompositionTests
{
    [Fact]
    public void Product_composition_registers_migration_runtime_and_routes()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["Sync:Enabled"] = "false";
        ConfigureProductionSecurity(builder);
        builder.Services.AddSignalR();
        builder.Services.AddSingleton(new RuntimeConfig());
        builder.Services.AddSingleton(TimeProvider.System);

        var catalog = builder.AddEdgeGatewayModules();
        using var app = builder.Build();
        catalog.MapEndpoints(app);

        Assert.NotNull(app.Services.GetService<IMigrationRepository>());
        Assert.NotNull(app.Services.GetService<BrownfieldMigrationService>());
        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();
        Assert.Contains("/api/migrations/", routes);
        Assert.Contains("/api/migrations/{id}/mappings", routes);
        Assert.Contains("/api/migrations/{id}/reference-samples", routes);
        Assert.Contains("/api/migrations/{id}/parity", routes);
    }

    [Theory]
    [InlineData("GET", "/api/migrations/", RbacRoleLevel.Supervisor)]
    [InlineData("GET", "/api/migrations/x", RbacRoleLevel.Supervisor)]
    [InlineData("GET", "/api/migrations/x/mappings", RbacRoleLevel.Supervisor)]
    [InlineData("GET", "/api/migrations/x/parity", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/migrations/", RbacRoleLevel.Supervisor)]
    [InlineData("PUT", "/api/migrations/x/mappings", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/migrations/x/start-shadow", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/migrations/x/reference-samples", RbacRoleLevel.Supervisor)]
    public void Migration_api_requires_engineering_supervisor_for_read_and_write(string method, string path, RbacRoleLevel expected)
        => Assert.Equal(expected, ApiAccessPolicy.MinimumRoleFor(method, path));

    private static void ConfigureProductionSecurity(WebApplicationBuilder builder)
    {
        builder.Configuration["Jwt:Secret"] = "0123456789abcdef0123456789abcdef0123456789abcdef";
        builder.Configuration["Jwt:Username"] = "field-admin";
        builder.Configuration["Jwt:Password"] = "A-Strong-Field-Password-2026!";
        builder.Configuration["Ingress:RequireHttps"] = "true";
        builder.Configuration["ForwardedHeaders:KnownProxies"] = "172.31.237.10";
        builder.Configuration["OpcUa:AcceptUntrustedCertificates"] = "false";
    }
}
