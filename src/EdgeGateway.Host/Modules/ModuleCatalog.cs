using EdgeGateway.Host.Deployment;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Host.Migration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EdgeGateway.Host.Modules;

public enum ModulePlane { Foundation, Data, Control, Intelligence, Presentation }

/// <summary>The single runtime contract for an EdgeGateway product module.</summary>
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
        // Restore is intentionally applied before any module can instantiate a
        // SqliteConnectionFactory or migrator. A failed verification aborts startup.
        PendingRestoreBootstrap.ApplyIfPending(configuration);
        // A restored database may rewrite release-state to the release that produced
        // the backup. Validate that state before migrations and capture an automatic
        // pre-upgrade safety backup whenever binary/schema identity changes.
        ReleaseStateBootstrap.PrepareBeforeMigration(configuration);

        foreach (var module in OrderedModules()) module.RegisterServices(services, configuration, environment);
        // P16 consumes persisted canonical alarm state rather than creating a
        // data-plane dependency on the maintenance intelligence plane.
        services.AddIncidentRuntime();
        // Phase 2 brownfield validation consumes canonical tags/current snapshots but
        // never writes process values; the incumbent SCADA remains authoritative.
        services.AddMigrationRuntime();
        // P21 is deliberately composed after all product modules because a portable
        // site package spans connections, tags, assets, SCADA, alarms and routes.
        // This runtime is export/preflight/stage only; it does not mutate live config.
        services.AddConfigurationPackageRuntime();
        // IHostedService.StartAsync runs after Program.cs completes migration/seed work,
        // so the new release marker is committed only after a successful upgrade.
        services.AddHostedService<ReleaseStateCommitService>();
        services.AddSingleton(this);
    }

    public void MapEndpoints(WebApplication app)
    {
        foreach (var module in OrderedModules()) module.MapEndpoints(app);
        app.MapIncidentRuntime();
        app.MapMigrationRuntime();
        app.MapConfigurationPackageRuntime();
    }
}
