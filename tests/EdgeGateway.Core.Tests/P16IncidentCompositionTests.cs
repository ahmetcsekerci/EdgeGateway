using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Core.Tests;

public sealed class P16IncidentCompositionTests
{
    [Fact]
    public void Product_composition_registers_incident_runtime_and_routes()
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

        Assert.NotNull(app.Services.GetService<IIncidentRepository>());
        Assert.NotNull(app.Services.GetService<IncidentService>());
        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();
        Assert.Contains("/api/incidents/", routes);
        Assert.Contains("/api/incidents/{id}", routes);
        Assert.Contains("/api/incidents/{id}/maintenance", routes);
        Assert.Contains("/api/incidents/{id}/transition", routes);
    }

    [Theory]
    [InlineData("GET", "/api/incidents/", RbacRoleLevel.Viewer)]
    [InlineData("GET", "/api/incidents/abc", RbacRoleLevel.Viewer)]
    [InlineData("POST", "/api/incidents/", RbacRoleLevel.Supervisor)]
    [InlineData("PUT", "/api/incidents/abc/diagnosis", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/incidents/abc/maintenance", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/incidents/abc/transition", RbacRoleLevel.Supervisor)]
    public void Incident_api_uses_fail_closed_default_role_boundaries(string method, string path, RbacRoleLevel expected)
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
