using EdgeGateway.Core.Deployment;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Deployment;

public static class ConfigurationRetirementDomains
{
    public const string Connections = "connections";
    public const string Tags = "tags";
    public const string DataRoutes = "dataRoutes";
    public const string Sites = "sites";
    public const string Assets = "assets";
    public const string Devices = "devices";
    public const string AssetTemplates = "assetTemplates";
    public const string Layouts = "layouts";
    public const string ScadaScreens = "scadaScreens";
    public const string ScadaTemplates = "scadaTemplates";
    public const string AlarmRules = "alarmRules";
}

public sealed record ConfigurationRetirementRecord(
    string Domain,
    string Identity,
    DateTimeOffset RetiredAtUtc,
    string RetiredBy,
    string Reason,
    string? ReplacementId,
    string? SourcePackageId);

/// <summary>
/// Central audit source for configuration identities intentionally removed from active
/// engineering. Physical rows are retained so historian, alarm, incident, work-order
/// and SCADA revision references remain resolvable.
/// </summary>
public sealed class ConfigurationRetirementStore(ISqliteConnectionFactory factory)
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS configuration_retirements(
            domain TEXT NOT NULL,
            identity TEXT NOT NULL,
            retired_at_utc TEXT NOT NULL,
            retired_by TEXT NOT NULL,
            reason TEXT NOT NULL,
            replacement_id TEXT NULL,
            source_package_id TEXT NULL,
            PRIMARY KEY(domain, identity)
        );
        CREATE INDEX IF NOT EXISTS IX_configuration_retirements_time
            ON configuration_retirements(retired_at_utc DESC);
        """;

    public void EnsureSchema()
    {
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<ConfigurationRetirementRecord> List()
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT domain,identity,retired_at_utc,retired_by,reason,replacement_id,source_package_id FROM configuration_retirements ORDER BY retired_at_utc DESC,domain,identity";
        using var reader = command.ExecuteReader();
        var result = new List<ConfigurationRetirementRecord>();
        while (reader.Read())
        {
            result.Add(new ConfigurationRetirementRecord(
                reader.GetString(0),
                reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }
        return result;
    }

    public HashSet<string> RetiredIds(string domain)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT identity FROM configuration_retirements WHERE domain=@domain";
        command.Parameters.AddWithValue("@domain", domain);
        using var reader = command.ExecuteReader();
        var result = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read()) result.Add(reader.GetString(0));
        return result;
    }

    public void Retire(
        string domain,
        string identity,
        string actor,
        string reason,
        string? sourcePackageId,
        string? replacementId = null)
    {
        ValidateIdentity(domain, identity);
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO configuration_retirements(domain,identity,retired_at_utc,retired_by,reason,replacement_id,source_package_id)
            VALUES(@domain,@identity,@at,@actor,@reason,@replacement,@package)
            ON CONFLICT(domain,identity) DO UPDATE SET
              retired_at_utc=excluded.retired_at_utc,
              retired_by=excluded.retired_by,
              reason=excluded.reason,
              replacement_id=excluded.replacement_id,
              source_package_id=excluded.source_package_id;
            """;
        command.Parameters.AddWithValue("@domain", domain);
        command.Parameters.AddWithValue("@identity", identity);
        command.Parameters.AddWithValue("@at", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@actor", Normalize(actor, "configuration-deployment"));
        command.Parameters.AddWithValue("@reason", Normalize(reason, "Removed from signed active configuration."));
        command.Parameters.AddWithValue("@replacement", (object?)replacementId ?? DBNull.Value);
        command.Parameters.AddWithValue("@package", (object?)sourcePackageId ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public void Reactivate(string domain, string identity)
    {
        ValidateIdentity(domain, identity);
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM configuration_retirements WHERE domain=@domain AND identity=@identity";
        command.Parameters.AddWithValue("@domain", domain);
        command.Parameters.AddWithValue("@identity", identity);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Produces the logical active configuration. Retired physical rows are preserved
    /// in SQLite but excluded from signed export, drift calculation and later packages.
    /// </summary>
    public PortableConfigurationDocument ActiveProjection(PortableConfigurationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var connections = RetiredIds(ConfigurationRetirementDomains.Connections);
        var tags = RetiredIds(ConfigurationRetirementDomains.Tags);
        var routes = RetiredIds(ConfigurationRetirementDomains.DataRoutes);
        var sites = RetiredIds(ConfigurationRetirementDomains.Sites);
        var assets = RetiredIds(ConfigurationRetirementDomains.Assets);
        var devices = RetiredIds(ConfigurationRetirementDomains.Devices);
        var templates = RetiredIds(ConfigurationRetirementDomains.AssetTemplates);
        var layouts = RetiredIds(ConfigurationRetirementDomains.Layouts);
        var screens = RetiredIds(ConfigurationRetirementDomains.ScadaScreens);
        var scadaTemplates = RetiredIds(ConfigurationRetirementDomains.ScadaTemplates);
        var alarms = RetiredIds(ConfigurationRetirementDomains.AlarmRules);

        document.Connections = document.Connections.Where(x => !connections.Contains(x.Id)).ToList();
        document.Tags = document.Tags.Where(x => !tags.Contains(x.TagId)).ToList();
        document.DataRoutes = document.DataRoutes.Where(x => !routes.Contains(x.Id)).ToList();
        document.Sites = document.Sites.Where(x => !sites.Contains(x.Id)).ToList();
        document.Assets = document.Assets.Where(x => !assets.Contains(x.Id)).ToList();
        document.Devices = document.Devices.Where(x => !devices.Contains(x.Id)).ToList();
        document.AssetTemplates = document.AssetTemplates.Where(x => !templates.Contains(x.Id)).ToList();
        document.Layouts = document.Layouts.Where(x => !layouts.Contains(x.Id)).ToList();
        document.AlarmRules = document.AlarmRules.Where(x => !alarms.Contains(x.Id)).ToList();

        document.ScadaEngineering.Screens = document.ScadaEngineering.Screens
            .Where(x => !screens.Contains(x.Id)).ToList();
        document.ScadaEngineering.Revisions = document.ScadaEngineering.Revisions
            .Where(x => !screens.Contains(x.ScreenId)).ToList();
        document.ScadaEngineering.Templates = document.ScadaEngineering.Templates
            .Where(x => !scadaTemplates.Contains(x.Id)).ToList();
        document.ScadaEngineering.TemplateRevisions = document.ScadaEngineering.TemplateRevisions
            .Where(x => !scadaTemplates.Contains(x.TemplateId)).ToList();
        return document;
    }

    private static void ValidateIdentity(string domain, string identity)
    {
        if (string.IsNullOrWhiteSpace(domain)) throw new ArgumentException("Retirement domain is required.", nameof(domain));
        if (string.IsNullOrWhiteSpace(identity)) throw new ArgumentException("Retirement identity is required.", nameof(identity));
        if (domain.Length > 64 || identity.Length > 512)
            throw new ArgumentException("Retirement domain or identity exceeds supported bounds.");
    }

    private static string Normalize(string? value, string fallback)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length > 1000) normalized = normalized[..1000];
        return string.IsNullOrWhiteSpace(normalized) ? fallback : normalized;
    }
}

/// <summary>
/// Maps apply-plan removals to non-destructive domain retirement and native runtime
/// deactivation. Everything runs against the candidate database, never the live DB.
/// </summary>
internal static class ConfigurationRetirementDeployment
{
    public static void ReactivateTargetIdentities(
        ISqliteConnectionFactory factory,
        PortableConfigurationDocument target)
    {
        var store = new ConfigurationRetirementStore(factory);
        foreach (var value in target.Connections) store.Reactivate(ConfigurationRetirementDomains.Connections, value.Id);
        foreach (var value in target.Tags) store.Reactivate(ConfigurationRetirementDomains.Tags, value.TagId);
        foreach (var value in target.DataRoutes) store.Reactivate(ConfigurationRetirementDomains.DataRoutes, value.Id);
        foreach (var value in target.Sites) store.Reactivate(ConfigurationRetirementDomains.Sites, value.Id);
        foreach (var value in target.Assets) store.Reactivate(ConfigurationRetirementDomains.Assets, value.Id);
        foreach (var value in target.Devices) store.Reactivate(ConfigurationRetirementDomains.Devices, value.Id);
        foreach (var value in target.AssetTemplates) store.Reactivate(ConfigurationRetirementDomains.AssetTemplates, value.Id);
        foreach (var value in target.Layouts) store.Reactivate(ConfigurationRetirementDomains.Layouts, value.Id);
        foreach (var value in target.ScadaEngineering.Screens.Where(x => x.PublishedRevision.HasValue))
            store.Reactivate(ConfigurationRetirementDomains.ScadaScreens, value.Id);
        foreach (var value in target.ScadaEngineering.Templates.Where(x => x.PublishedRevision.HasValue))
            store.Reactivate(ConfigurationRetirementDomains.ScadaTemplates, value.Id);
        foreach (var value in target.AlarmRules) store.Reactivate(ConfigurationRetirementDomains.AlarmRules, value.Id);
    }

    public static void ApplyRemovals(
        ISqliteConnectionFactory factory,
        ConfigurationApplyPlan plan,
        string actor,
        string reason,
        string packageId)
    {
        var store = new ConfigurationRetirementStore(factory);
        var adapters = new SqliteAdapterInstanceRepository(factory);
        var tags = new SqliteTagRepository(factory);
        var routes = new SqliteDataRouteRepository(factory);
        var alarms = new SqliteScadaAlarmRepository(factory);

        foreach (var domain in plan.Domains.Where(x => x.RemovedCount > 0))
        {
            foreach (var id in domain.RemovedIds)
            {
                switch (domain.Domain)
                {
                    case "Connections":
                    {
                        var record = adapters.GetByIdAsync(id).GetAwaiter().GetResult();
                        if (record is not null)
                        {
                            record.Enabled = false;
                            adapters.UpsertAsync(record).GetAwaiter().GetResult();
                        }
                        store.Retire(ConfigurationRetirementDomains.Connections, id, actor, reason, packageId);
                        break;
                    }
                    case "Tags":
                    {
                        var tag = tags.GetByTagIdAsync(id).GetAwaiter().GetResult();
                        if (tag is not null)
                        {
                            tag.Enabled = false;
                            tag.Writable = false;
                            tags.UpdateAsync(tag).GetAwaiter().GetResult();
                        }
                        store.Retire(ConfigurationRetirementDomains.Tags, id, actor, reason, packageId);
                        break;
                    }
                    case "Data routes":
                    {
                        var route = routes.GetAsync(id).GetAwaiter().GetResult();
                        if (route is not null)
                        {
                            route.Enabled = false;
                            routes.UpsertAsync(route).GetAwaiter().GetResult();
                        }
                        store.Retire(ConfigurationRetirementDomains.DataRoutes, id, actor, reason, packageId);
                        break;
                    }
                    case "Sites":
                        store.Retire(ConfigurationRetirementDomains.Sites, id, actor, reason, packageId);
                        break;
                    case "Assets":
                        store.Retire(ConfigurationRetirementDomains.Assets, id, actor, reason, packageId);
                        break;
                    case "Devices":
                        store.Retire(ConfigurationRetirementDomains.Devices, id, actor, reason, packageId);
                        break;
                    case "Asset templates":
                        store.Retire(ConfigurationRetirementDomains.AssetTemplates, id, actor, reason, packageId);
                        break;
                    case "Layouts":
                        store.Retire(ConfigurationRetirementDomains.Layouts, id, actor, reason, packageId);
                        break;
                    case "Alarm rules":
                    {
                        var rule = alarms.GetRuleByIdAsync(id).GetAwaiter().GetResult();
                        if (rule is not null)
                        {
                            rule.IsEnabled = false;
                            rule.ArchivedAt = DateTimeOffset.UtcNow;
                            alarms.SaveRuleAsync(rule).GetAwaiter().GetResult();
                        }
                        store.Retire(ConfigurationRetirementDomains.AlarmRules, id, actor, reason, packageId);
                        break;
                    }
                    case "SCADA engineering":
                        RetireScadaIdentity(factory, store, id, actor, reason, packageId);
                        break;
                    default:
                        throw new InvalidOperationException($"Configuration domain '{domain.Domain}' does not support retirement.");
                }
            }
        }
    }

    private static void RetireScadaIdentity(
        ISqliteConnectionFactory factory,
        ConfigurationRetirementStore store,
        string projectedIdentity,
        string actor,
        string reason,
        string packageId)
    {
        var separator = projectedIdentity.IndexOf(':');
        if (separator <= 0 || separator == projectedIdentity.Length - 1)
            throw new InvalidDataException($"Invalid SCADA retirement identity '{projectedIdentity}'.");
        var kind = projectedIdentity[..separator];
        var identity = projectedIdentity[(separator + 1)..];
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();

        if (kind == "screen")
        {
            command.CommandText = "UPDATE scada_screens SET lifecycle='Archived',published_revision=NULL,updated_at=@now WHERE id=@id";
            command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("@id", identity);
            command.ExecuteNonQuery();
            store.Retire(ConfigurationRetirementDomains.ScadaScreens, identity, actor, reason, packageId);
            return;
        }
        if (kind == "template")
        {
            command.CommandText = "UPDATE scada_templates SET published_revision=NULL,updated_at=@now WHERE id=@id";
            command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("@id", identity);
            command.ExecuteNonQuery();
            store.Retire(ConfigurationRetirementDomains.ScadaTemplates, identity, actor, reason, packageId);
            return;
        }

        throw new InvalidDataException($"Unsupported SCADA retirement kind '{kind}'.");
    }
}
