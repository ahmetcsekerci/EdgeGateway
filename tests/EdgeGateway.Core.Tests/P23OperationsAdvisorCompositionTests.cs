using EdgeGateway.Core.Intelligence;
using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Core.Tests;

public sealed class P23OperationsAdvisorCompositionTests
{
    [Fact]
    public void Product_composition_registers_advisory_provider_service_and_route()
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

        Assert.NotNull(app.Services.GetService<OperationsAdvisorService>());
        Assert.NotNull(app.Services.GetService<IOperationsAdvisoryProvider>());

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();
        Assert.Contains("/api/ai/operations-investigate", routes);
    }

    [Fact]
    public void Operations_advisor_is_supervisor_only()
        => Assert.Equal(
            RbacRoleLevel.Supervisor,
            ApiAccessPolicy.MinimumRoleFor("POST", "/api/ai/operations-investigate"));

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
