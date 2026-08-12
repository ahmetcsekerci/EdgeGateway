using EdgeGateway.Host.Modules;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P11ArchitectureTests
{
    [Fact]
    public void Module_graph_is_valid_and_acyclic()
    {
        ModuleCatalog.Validate();
    }

    [Fact]
    public void Data_plane_is_independent_from_intelligence_and_presentation()
    {
        var modules = ModuleCatalog.All.ToDictionary(x => x.Name, StringComparer.Ordinal);

        foreach (var module in ModuleCatalog.All.Where(x => x.Plane == ModulePlane.Data))
        {
            foreach (var dependencyName in module.DependsOn)
            {
                var dependency = modules[dependencyName];
                Assert.DoesNotContain(
                    dependency.Plane,
                    new[] { ModulePlane.Intelligence, ModulePlane.Presentation });
            }
        }
    }

    [Fact]
    public void Intelligence_modules_do_not_own_control_or_protocol_paths()
    {
        foreach (var module in ModuleCatalog.All.Where(x => x.Plane == ModulePlane.Intelligence))
        {
            Assert.DoesNotContain(module.OwnedPathPrefixes,
                path => path.StartsWith("Adapters", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(module.OwnedPathPrefixes,
                path => path.Contains("TagWrite", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Control_requires_explicit_protocol_and_HA_dependencies()
    {
        var control = ModuleCatalog.Get(ModuleCatalog.Control);
        Assert.Contains(ModuleCatalog.Protocols, control.DependsOn);
        Assert.Contains(ModuleCatalog.HighAvailability, control.DependsOn);
        Assert.Contains(ModuleCatalog.Security, control.DependsOn);
    }

    [Fact]
    public void Every_module_has_explicit_source_ownership()
    {
        Assert.All(ModuleCatalog.All, module => Assert.NotEmpty(module.OwnedPathPrefixes));
    }
}
