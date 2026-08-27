using EdgeGateway.Host.Analytics;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Core.Tests;

public sealed class P22ReliabilityCompositionTests
{
    [Fact]
    public void Product_composition_registers_reliability_service_and_route()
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

        Assert.NotNull(app.Services.GetService<ReliabilityService>());
        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();
        Assert.Contains("/api/reliability", routes);
    }

    [Fact]
    public void Reliability_api_is_authenticated_viewer_read_only()
        => Assert.Equal(RbacRoleLevel.Viewer, ApiAccessPolicy.MinimumRoleFor("GET", "/api/reliability"));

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
