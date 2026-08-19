using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Analytics;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Host.Migration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EdgeGateway.Host.Modules;

public enum ModulePlane { Foundation, Data, Control, Intelligence, Presentation }

public interface IEdgeModule
{
    string Id { get; }
    string Capability { get; }
    ModulePlane Plane { get; }
    IReadOnlyList<string> Dependencies { get; }
    IReadOnlyList<string> OwnedPathPrefixes { get; }
    IReadOnlyList<Type> HostedServices => [];
    void RegisterServices(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment);
    void MapEndpoints(WebApplication app);
}

public sealed class ModuleCatalog
{
    private readonly Dictionary<string, IEdgeModule> _modules = new(StringComparer.Ordinal);
    public IReadOnlyCollection<IEdgeModule> Modules => _modules.Values;

    public ModuleCatalog Register(IEdgeModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (string.IsNullOrWhiteSpace(module.Id) || string.IsNullOrWhiteSpace(module.Capability))
            throw new InvalidOperationException("Module ID and capability ownership are required.");
        if (!_modules.TryAdd(module.Id, module))
            throw new InvalidOperationException($"Duplicate module registration for '{module.Id}'.");
        return this;
    }

    public IReadOnlyList<IEdgeModule> OrderedModules()
    {
        Validate();
        var remaining = _modules.ToDictionary(x => x.Key, x => x.Value.Dependencies.Count, StringComparer.Ordinal);
        var dependents = _modules.Keys.ToDictionary(x => x, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var module in _modules.Values)
            foreach (var dependency in module.Dependencies)
                dependents[dependency].Add(module.Id);

        var ready = new SortedSet<string>(remaining.Where(x => x.Value == 0).Select(x => x.Key), StringComparer.Ordinal);
        var ordered = new List<IEdgeModule>(_modules.Count);
        while (ready.Count > 0)
        {
            var id = ready.Min!;
            ready.Remove(id);
            ordered.Add(_modules[id]);
            foreach (var dependent in dependents[id].Order(StringComparer.Ordinal))
                if (--remaining[dependent] == 0) ready.Add(dependent);
        }
        if (ordered.Count != _modules.Count)
            throw new InvalidOperationException($"Module dependency cycle detected involving: {string.Join(", ", remaining.Where(x => x.Value > 0).Select(x => x.Key).Order())}.");
        return ordered;
    }

    public void Validate()
    {
        foreach (var module in _modules.Values)
        {
            if (module.OwnedPathPrefixes.Count == 0)
                throw new InvalidOperationException($"Module '{module.Id}' must declare source ownership.");
            if (module.Dependencies.Distinct(StringComparer.Ordinal).Count() != module.Dependencies.Count)
                throw new InvalidOperationException($"Module '{module.Id}' declares a dependency more than once.");
            foreach (var dependency in module.Dependencies)
            {
                if (dependency == module.Id) throw new InvalidOperationException($"Module '{module.Id}' cannot depend on itself.");
                if (!_modules.ContainsKey(dependency)) throw new InvalidOperationException($"Module '{module.Id}' depends on missing module '{dependency}'.");
                var target = _modules[dependency];
                if (module.Plane == ModulePlane.Data && target.Plane is ModulePlane.Intelligence or ModulePlane.Presentation)
                    throw new InvalidOperationException($"Data-plane module '{module.Id}' cannot depend on {target.Plane} module '{target.Id}'.");
            }
        }
        DetectCycles();
    }

    private void DetectCycles()
    {
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in _modules.Keys.Order(StringComparer.Ordinal)) Visit(id, []);
        void Visit(string id, List<string> path)
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id)) throw new InvalidOperationException($"Module dependency cycle detected: {string.Join(" -> ", path.Append(id))}.");
            path.Add(id);
            foreach (var dependency in _modules[id].Dependencies) Visit(dependency, path);
            path.RemoveAt(path.Count - 1); visiting.Remove(id); visited.Add(id);
        }
    }

    public void RegisterServices(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ProductionSecurityHardening.Apply(services, configuration, environment);

        // Program.cs has already loaded RuntimeConfig and registered the exact instance
        // that workers will consume. Coordinated activation therefore receives that
        // instance and refreshes it in-place after config.json commits, avoiding a
        // second restart just to make the new runtime settings visible.
        var loadedRuntimeConfig = services
            .LastOrDefault(x => x.ServiceType == typeof(RuntimeConfig))?
            .ImplementationInstance as RuntimeConfig;

        // Restore remains the highest-priority recovery operation. If a restore and a
        // signed-config activation marker somehow coexist, restore runs first; the
        // activation baseline check then rejects any stale plan rather than overwriting
        // the newly restored configuration.
        PendingRestoreBootstrap.ApplyIfPending(configuration);
        PendingConfigurationActivationBootstrap.ApplyIfPending(configuration, loadedRuntimeConfig);
        ReleaseStateBootstrap.PrepareBeforeMigration(configuration);

        foreach (var module in OrderedModules()) module.RegisterServices(services, configuration, environment);
        services.AddIncidentRuntime();
        services.AddReliabilityRuntime();
        services.AddOperationsAdvisorRuntime();
        services.AddMigrationRuntime();
        services.AddConfigurationPackageRuntime();
        services.AddSupportBundleRuntime();
        services.AddRecoveryRuntime();
        services.AddHostedService<ReleaseStateCommitService>();
        services.AddSingleton(this);
    }

    public void MapEndpoints(WebApplication app)
    {
        foreach (var module in OrderedModules()) module.MapEndpoints(app);
        app.MapIncidentRuntime();
        app.MapReliabilityRuntime();
        app.MapOperationsAdvisorRuntime();
        app.MapMigrationRuntime();
        app.MapConfigurationPackageRuntime();
        app.MapSupportBundleRuntime();
        app.MapRecoveryRuntime();
    }
}
