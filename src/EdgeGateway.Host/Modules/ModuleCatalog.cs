namespace EdgeGateway.Host.Modules;

public enum ModulePlane
{
    Foundation,
    Data,
    Control,
    Intelligence,
    Presentation
}

public sealed record EdgeModule(
    string Name,
    ModulePlane Plane,
    IReadOnlyList<string> DependsOn,
    IReadOnlyList<string> OwnedPathPrefixes);

/// <summary>
/// Executable architecture contract for the EdgeGateway modular monolith.
/// Module ownership and dependency direction live here rather than being implicit
/// in folder names. Tests validate the graph and source ownership continuously.
/// </summary>
public static class ModuleCatalog
{
    public const string Infrastructure = "Infrastructure";
    public const string Security = "Security";
    public const string Protocols = "Protocols";
    public const string Historian = "Historian";
    public const string Alarms = "Alarms";
    public const string Control = "Control";
    public const string Scada = "Scada";
    public const string Operations = "Operations";
    public const string Reporting = "Reporting";
    public const string Ai = "Ai";
    public const string HighAvailability = "HighAvailability";

    public static IReadOnlyList<EdgeModule> All { get; } =
    [
        new(Infrastructure, ModulePlane.Foundation, [],
            ["Infrastructure", "Config", "Deployment"]),
        new(Security, ModulePlane.Control, [Infrastructure],
            ["Security", "Auth"]),
        new(Protocols, ModulePlane.Data, [Infrastructure],
            ["Adapters"]),
        new(Historian, ModulePlane.Data, [Infrastructure],
            ["Workers/DataSync", "Scada/History"]),
        new(Alarms, ModulePlane.Data, [Historian],
            ["Alarm"]),
        new(HighAvailability, ModulePlane.Control, [Infrastructure],
            ["HighAvailability"]),
        new(Control, ModulePlane.Control, [Security, Protocols, HighAvailability, Infrastructure],
            ["Scada/TagWrite", "Scada/Sbo"]),
        new(Scada, ModulePlane.Presentation, [Historian, Alarms, Control],
            ["Scada"]),
        new(Operations, ModulePlane.Intelligence, [Historian, Alarms],
            ["Maintenance", "Kpi", "Notifications"]),
        new(Reporting, ModulePlane.Intelligence, [Historian, Alarms, Operations],
            ["Reporting"]),
        new(Ai, ModulePlane.Intelligence, [Historian, Alarms, Operations],
            ["Ai"])
    ];

    public static EdgeModule Get(string name) =>
        All.FirstOrDefault(module => string.Equals(module.Name, name, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"Unknown EdgeGateway module '{name}'.");

    public static bool CanDependOn(string moduleName, string dependencyName)
    {
        var module = Get(moduleName);
        return module.DependsOn.Contains(dependencyName, StringComparer.Ordinal);
    }

    public static void Validate()
    {
        var modules = All.ToDictionary(x => x.Name, StringComparer.Ordinal);
        if (modules.Count != All.Count)
            throw new InvalidOperationException("Module names must be unique.");

        foreach (var module in All)
        {
            if (module.OwnedPathPrefixes.Count == 0)
                throw new InvalidOperationException($"Module '{module.Name}' must own at least one source path.");

            foreach (var dependency in module.DependsOn)
            {
                if (!modules.ContainsKey(dependency))
                    throw new InvalidOperationException($"Module '{module.Name}' depends on unknown module '{dependency}'.");
                if (dependency == module.Name)
                    throw new InvalidOperationException($"Module '{module.Name}' cannot depend on itself.");
            }
        }

        // Data-plane code is deliberately independent of presentation/intelligence.
        // A telemetry/alarm path must keep working even if reporting, AI or UI fail.
        foreach (var module in All.Where(m => m.Plane == ModulePlane.Data))
        {
            foreach (var dependency in module.DependsOn.Select(Get))
            {
                if (dependency.Plane is ModulePlane.Intelligence or ModulePlane.Presentation)
                    throw new InvalidOperationException(
                        $"Data-plane module '{module.Name}' cannot depend on {dependency.Plane} module '{dependency.Name}'.");
            }
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in All) Visit(module.Name);
        return;

        void Visit(string name)
        {
            if (visited.Contains(name)) return;
            if (!visiting.Add(name))
                throw new InvalidOperationException($"Module dependency cycle detected at '{name}'.");
            foreach (var dependency in modules[name].DependsOn) Visit(dependency);
            visiting.Remove(name);
            visited.Add(name);
        }
    }
}
