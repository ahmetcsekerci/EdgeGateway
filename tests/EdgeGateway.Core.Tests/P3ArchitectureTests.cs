using EdgeGateway.Host.Modules;
using EdgeGateway.Host.Scada;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P3ArchitectureTests
{
    [Fact]
    public void ModuleCatalog_HasKnownAcyclicDependencies()
    {
        var catalog = EdgeGatewayModules.CreateCatalog();
        catalog.Validate();
        Assert.Equal(catalog.Modules.Count, catalog.Modules.Select(x => x.Id).Distinct().Count());
    }

    [Fact]
    public void Tag_control_does_not_depend_on_visualization_or_AI()
    {
        var tags = Assert.Single(EdgeGatewayModules.CreateCatalog().Modules, x => x.Id == EdgeGatewayModules.Tags);
        Assert.Contains(EdgeGatewayModules.Connectivity, tags.Dependencies);
        Assert.Contains(EdgeGatewayModules.HighAvailability, tags.Dependencies);
        Assert.DoesNotContain(EdgeGatewayModules.Visualization, tags.Dependencies);
        Assert.DoesNotContain(EdgeGatewayModules.AiAdvisory, tags.Dependencies);
    }

    [Fact]
    public void ControlPersistenceAndAccess_AreSeparateApplicationBoundaries()
    {
        Assert.True(typeof(IControlAuditStore).IsInterface);
        Assert.True(typeof(IControlAccessPolicyService).IsInterface);
        Assert.DoesNotContain(typeof(IControlAuditStore).GetMethods(), method => method.Name.Contains("ValidateWrite", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(IControlAccessPolicyService).GetMethods(), method => method.Name.Contains("Audit", StringComparison.Ordinal));
    }
}
