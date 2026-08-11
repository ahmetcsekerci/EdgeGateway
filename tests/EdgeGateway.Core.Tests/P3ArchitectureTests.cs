using EdgeGateway.Host.Modules;
using EdgeGateway.Host.Scada;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P3ArchitectureTests
{
    [Fact]
    public void ModuleCatalog_HasKnownAcyclicDependencies()
    {
        ModuleCatalog.Validate();
        Assert.Equal(ModuleCatalog.All.Count, ModuleCatalog.All.Select(x => x.Name).Distinct().Count());
    }

    [Fact]
    public void ControlModule_DoesNotDependOnScadaOrAi()
    {
        var control = Assert.Single(ModuleCatalog.All, x => x.Name == ModuleCatalog.Control);
        Assert.Contains(ModuleCatalog.Security, control.DependsOn);
        Assert.Contains(ModuleCatalog.Protocols, control.DependsOn);
        Assert.DoesNotContain(ModuleCatalog.Scada, control.DependsOn);
        Assert.DoesNotContain(ModuleCatalog.Ai, control.DependsOn);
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
