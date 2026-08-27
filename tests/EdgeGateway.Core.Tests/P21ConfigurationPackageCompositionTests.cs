using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Core.Tests;

public sealed class P21ConfigurationPackageCompositionTests
{
    [Fact]
    public void Product_composition_registers_configuration_package_runtime_and_admin_routes()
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

        Assert.NotNull(app.Services.GetService<ConfigurationPackageTrustStore>());
        Assert.NotNull(app.Services.GetService<ConfigurationPackageService>());

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToArray();

        Assert.Contains("/api/admin/configuration-packages/trust", routes);
        Assert.Contains("/api/admin/configuration-packages/export", routes);
        Assert.Contains("/api/admin/configuration-packages/preflight", routes);
        Assert.Contains("/api/admin/configuration-packages/stage", routes);
        Assert.Contains("/api/admin/configuration-packages/staged", routes);
    }

    [Theory]
    [InlineData("GET", "/api/admin/configuration-packages/trust")]
    [InlineData("POST", "/api/admin/configuration-packages/export")]
    [InlineData("POST", "/api/admin/configuration-packages/preflight")]
    [InlineData("POST", "/api/admin/configuration-packages/stage")]
    [InlineData("GET", "/api/admin/configuration-packages/staged")]
    public void Configuration_package_api_is_admin_only(string method, string path)
        => Assert.Equal(RbacRoleLevel.Admin, ApiAccessPolicy.MinimumRoleFor(method, path));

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
