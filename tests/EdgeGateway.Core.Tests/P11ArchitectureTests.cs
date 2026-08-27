using EdgeGateway.Host.Modules;
using EdgeGateway.Host.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P11ArchitectureTests
{
    [Fact] public void Production_graph_is_valid_and_acyclic() => EdgeGatewayModules.CreateCatalog().Validate();

    [Fact]
    public void Production_order_is_deterministic_independent_of_registration_order()
    {
        var expected = EdgeGatewayModules.CreateCatalog().OrderedModules().Select(x => x.Id).ToArray();
        var shuffled = new ModuleCatalog();
        foreach (var module in EdgeGatewayModules.CreateCatalog().Modules.Reverse()) shuffled.Register(module);
        Assert.Equal(expected, shuffled.OrderedModules().Select(x => x.Id));
    }

    [Fact]
    public void Duplicate_registration_is_rejected()
    {
        var module = new Stub("one"); var catalog = new ModuleCatalog().Register(module);
        Assert.Contains("Duplicate module", Assert.Throws<InvalidOperationException>(() => catalog.Register(module)).Message);
    }

    [Fact]
    public void Missing_dependency_is_rejected_with_module_names()
    {
        var catalog = new ModuleCatalog().Register(new Stub("consumer", ["absent"]));
        var error = Assert.Throws<InvalidOperationException>(() => catalog.Validate());
        Assert.Contains("consumer", error.Message); Assert.Contains("absent", error.Message);
    }

    [Fact]
    public void Cycle_is_rejected_with_useful_path()
    {
        var catalog = new ModuleCatalog().Register(new Stub("a", ["b"])).Register(new Stub("b", ["a"]));
        Assert.Contains("cycle", Assert.Throws<InvalidOperationException>(() => catalog.Validate()).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Every_active_module_has_unique_identity_capability_and_ownership()
    {
        var modules = EdgeGatewayModules.CreateCatalog().Modules;
        Assert.Equal(modules.Count, modules.Select(x => x.Capability).Distinct(StringComparer.Ordinal).Count());
        Assert.All(modules, m => { Assert.False(string.IsNullOrWhiteSpace(m.Id)); Assert.False(string.IsNullOrWhiteSpace(m.Capability)); Assert.NotEmpty(m.OwnedPathPrefixes); });
    }

    [Fact]
    public void Data_plane_is_independent_from_intelligence_and_presentation()
    {
        var modules = EdgeGatewayModules.CreateCatalog().Modules.ToDictionary(x => x.Id);
        Assert.All(modules.Values.Where(x => x.Plane == ModulePlane.Data), module =>
            Assert.DoesNotContain(module.Dependencies, id => modules[id].Plane is ModulePlane.Intelligence or ModulePlane.Presentation));
    }

    [Fact]
    public void Foundation_only_features_are_not_activated()
    {
        var ids = EdgeGatewayModules.CreateCatalog().Modules.Select(x => x.Id).ToArray();
        Assert.DoesNotContain(ids, x => x.Contains("fleet", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ids, x => x.Contains("operations-advisor", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ids, x => x.Contains("incident", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ids, x => x.Contains("backup-validator", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Hosted_services_have_explicit_module_ownership()
    {
        var workers = EdgeGatewayModules.CreateCatalog().Modules.SelectMany(x => x.HostedServices.Select(t => (x.Id, Worker:t))).ToArray();
        Assert.NotEmpty(workers); Assert.Equal(workers.Length, workers.Select(x => x.Worker).Distinct().Count());
    }

    [Fact]
    public void Production_registration_and_endpoint_mapping_smoke()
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
        Assert.Same(catalog, app.Services.GetRequiredService<ModuleCatalog>());
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(x => x.Endpoints).OfType<RouteEndpoint>().Select(x => x.RoutePattern.RawText).ToArray();
        Assert.Contains(routes, x => x?.StartsWith("/api/assets", StringComparison.Ordinal) == true); Assert.Contains("/hubs/edge", routes); Assert.Contains("/api/admin/backup", routes);
        var hub = ((IEndpointRouteBuilder)app).DataSources.SelectMany(x => x.Endpoints).OfType<RouteEndpoint>().Single(x => x.RoutePattern.RawText == "/hubs/edge");
        Assert.Contains(hub.Metadata.GetOrderedMetadata<IAuthorizeData>(), x => x.Policy == "RequireViewer");
    }

    private static void ConfigureProductionSecurity(WebApplicationBuilder builder)
    {
        builder.Configuration["Jwt:Secret"] = "0123456789abcdef0123456789abcdef0123456789abcdef";
        builder.Configuration["Jwt:Username"] = "field-admin";
        builder.Configuration["Jwt:Password"] = "A-Strong-Field-Password-2026!";
        builder.Configuration["Ingress:RequireHttps"] = "true";
        builder.Configuration["ForwardedHeaders:KnownProxies"] = "172.31.237.10";
        builder.Configuration["OpcUa:AcceptUntrustedCertificates"] = "false";
    }

    private sealed class Stub(string id, string[]? dependencies = null) : IEdgeModule
    {
        public string Id => id; public string Capability => id; public ModulePlane Plane => ModulePlane.Foundation;
        public IReadOnlyList<string> Dependencies => dependencies ?? []; public IReadOnlyList<string> OwnedPathPrefixes => [id];
        public void RegisterServices(IServiceCollection s, IConfiguration c, IHostEnvironment e) { }
        public void MapEndpoints(WebApplication app) { }
    }
}
