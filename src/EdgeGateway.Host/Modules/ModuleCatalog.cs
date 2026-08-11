namespace EdgeGateway.Host.Modules;

public sealed record EdgeModule(string Name, IReadOnlyList<string> DependsOn);

/// <summary>
/// Architectural contract for the modular monolith. The catalog makes ownership and
/// dependency direction executable/testable instead of implicit in folder names.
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

    public static IReadOnlyList<EdgeModule> All { get; } =
    [
        new(Infrastructure, []),
        new(Security, [Infrastructure]),
        new(Protocols, [Infrastructure]),
        new(Historian, [Infrastructure]),
        new(Alarms, [Historian]),
        new(Control, [Security, Protocols, Infrastructure]),
        new(Scada, [Historian, Alarms, Control]),
        new(Operations, [Historian, Alarms]),
        new(Reporting, [Historian, Alarms, Operations]),
        new(Ai, [Historian, Alarms, Operations])
    ];

    public static void Validate()
    {
        var modules = All.ToDictionary(x => x.Name, StringComparer.Ordinal);
        foreach (var module in All)
        {
            foreach (var dependency in module.DependsOn)
                if (!modules.ContainsKey(dependency))
                    throw new InvalidOperationException($"Module '{module.Name}' depends on unknown module '{dependency}'.");
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in All) Visit(module.Name);
        return;

        void Visit(string name)
        {
            if (visited.Contains(name)) return;
            if (!visiting.Add(name)) throw new InvalidOperationException($"Module dependency cycle detected at '{name}'.");
            foreach (var dependency in modules[name].DependsOn) Visit(dependency);
            visiting.Remove(name);
            visited.Add(name);
        }
    }
}
