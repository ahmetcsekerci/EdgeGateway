using System.Globalization;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// SQLite incident store with normalized alarm/work-order links and append-only audit history.
/// </summary>
public sealed class SqliteIncidentRepository : IIncidentRepository
{
    private const string Columns =
        "id, title, description, state, asset_id, root_cause, resolution, downtime_category, " +
        "created_at, updated_at, resolved_at, closed_at";

    private const string AliasedColumns =
        "i.id, i.title, i.description, i.state, i.asset_id, i.root_cause, i.resolution, i.downtime_category, " +
        "i.created_at, i.updated_at, i.resolved_at, i.closed_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteIncidentRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<Incident>> GetAllAsync(
        IncidentState? state = null,
        string? assetId = null,
        CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        var sql = new StringBuilder($"SELECT {Columns} FROM incidents");
        var where = new List<string>();
        if (state.HasValue)
        {
            where.Add("state = @state");
            cmd.Parameters.AddWithValue("@state", state.Value.ToString());
        }
        if (!string.IsNullOrWhiteSpace(assetId))
        {
            where.Add("asset_id = @asset");
            cmd.Parameters.AddWithValue("@asset", assetId.Trim());
        }
        if (where.Count > 0) sql.Append(" WHERE ").Append(string.Join(" AND ", where));
        sql.Append(" ORDER BY created_at DESC");
        cmd.CommandText = sql.ToString();

        var incidents = new List<Incident>();
        using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct)) incidents.Add(MapBase(reader));
        }

        foreach (var incident in incidents)
            await PopulateRelationsAsync(incident, ct);
        return incidents;
    }

    public async Task<Incident?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        Incident? incident;
        using (var conn = _db.CreateConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM incidents WHERE id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            incident = await reader.ReadAsync(ct) ? MapBase(reader) : null;
        }

        if (incident is not null) await PopulateRelationsAsync(incident, ct);
        return incident;
    }

    public async Task<Incident?> FindByAlarmAsync(long alarmId, CancellationToken ct = default)
    {
        Incident? incident;
        using (var conn = _db.CreateConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT {AliasedColumns}
                FROM incidents i
                INNER JOIN incident_alarm_links l ON l.incident_id = i.id
                WHERE l.alarm_id = @alarm
                LIMIT 1
                """;
            cmd.Parameters.AddWithValue("@alarm", alarmId);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            incident = await reader.ReadAsync(ct) ? MapBase(reader) : null;
        }

        if (incident is not null) await PopulateRelationsAsync(incident, ct);
        return incident;
    }

    public async Task<Incident?> FindActiveByAlarmRuleAsync(string alarmRuleId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(alarmRuleId)) return null;

        Incident? incident;
        using (var conn = _db.CreateConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT DISTINCT {AliasedColumns}
                FROM incidents i
                INNER JOIN incident_alarm_links l ON l.incident_id = i.id
                INNER JOIN alarm_events e ON e.id = l.alarm_id
                WHERE e.rule_id = @rule
                  AND i.state IN ('Open', 'Investigating', 'Mitigated')
                ORDER BY i.created_at DESC
                LIMIT 1
                """;
            cmd.Parameters.AddWithValue("@rule", alarmRuleId.Trim());
            using var reader = await cmd.ExecuteReaderAsync(ct);
            incident = await reader.ReadAsync(ct) ? MapBase(reader) : null;
        }

        if (incident is not null) await PopulateRelationsAsync(incident, ct);
        return incident;
    }

    public async Task<Incident> CreateAsync(Incident incident, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(incident.Id)) incident.Id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        if (incident.CreatedAt == default) incident.CreatedAt = now;
        if (incident.UpdatedAt == default) incident.UpdatedAt = incident.CreatedAt;

        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO incidents
                    (id, title, description, state, asset_id, root_cause, resolution, downtime_category,
                     created_at, updated_at, resolved_at, closed_at)
                VALUES
                    (@id, @title, @description, @state, @asset, @root, @resolution, @downtime,
                     @created, @updated, @resolved, @closed)
                """;
            Bind(cmd, incident);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await PersistRelationsAndAuditAsync(conn, tx, incident, ct);
        tx.Commit();
        return (await GetByIdAsync(incident.Id, ct))!;
    }

    public async Task<Incident?> UpdateAsync(Incident incident, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(incident.Id)) return null;
        incident.UpdatedAt = incident.UpdatedAt == default ? DateTimeOffset.UtcNow : incident.UpdatedAt;

        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        int rows;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE incidents SET
                    title = @title,
                    description = @description,
                    state = @state,
                    asset_id = @asset,
                    root_cause = @root,
                    resolution = @resolution,
                    downtime_category = @downtime,
                    updated_at = @updated,
                    resolved_at = @resolved,
                    closed_at = @closed
                WHERE id = @id
                """;
            Bind(cmd, incident);
            rows = await cmd.ExecuteNonQueryAsync(ct);
        }
        if (rows == 0)
        {
            tx.Rollback();
            return null;
        }

        await PersistRelationsAndAuditAsync(conn, tx, incident, ct);
        tx.Commit();
        return await GetByIdAsync(incident.Id, ct);
    }

    private static void Bind(SqliteCommand cmd, Incident incident)
    {
        cmd.Parameters.AddWithValue("@id", incident.Id);
        cmd.Parameters.AddWithValue("@title", incident.Title ?? string.Empty);
        cmd.Parameters.AddWithValue("@description", incident.Description ?? string.Empty);
        cmd.Parameters.AddWithValue("@state", incident.State.ToString());
        cmd.Parameters.AddWithValue("@asset", (object?)Normalize(incident.AssetId) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@root", (object?)Normalize(incident.RootCause) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@resolution", (object?)Normalize(incident.Resolution) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@downtime", (object?)Normalize(incident.DowntimeCategory) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created", Iso(incident.CreatedAt));
        cmd.Parameters.AddWithValue("@updated", Iso(incident.UpdatedAt));
        cmd.Parameters.AddWithValue("@resolved", (object?)Iso(incident.ResolvedAt) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@closed", (object?)Iso(incident.ClosedAt) ?? DBNull.Value);
    }

    private static async Task PersistRelationsAndAuditAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        Incident incident,
        CancellationToken ct)
    {
        foreach (var alarmId in incident.AlarmIds.Where(x => x > 0).Distinct())
        {
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR IGNORE INTO incident_alarm_links(incident_id, alarm_id) VALUES(@incident, @alarm)";
                cmd.Parameters.AddWithValue("@incident", incident.Id);
                cmd.Parameters.AddWithValue("@alarm", alarmId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await EnsureExclusiveOwnerAsync(
                conn, tx,
                "incident_alarm_links", "alarm_id", alarmId,
                incident.Id, $"Alarm event {alarmId}", ct);
        }

        foreach (var workOrderId in incident.WorkOrderIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var normalizedId = workOrderId.Trim();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR IGNORE INTO incident_work_order_links(incident_id, work_order_id) VALUES(@incident, @workorder)";
                cmd.Parameters.AddWithValue("@incident", incident.Id);
                cmd.Parameters.AddWithValue("@workorder", normalizedId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await EnsureExclusiveOwnerAsync(
                conn, tx,
                "incident_work_order_links", "work_order_id", normalizedId,
                incident.Id, $"Work order {normalizedId}", ct);
        }

        foreach (var audit in incident.Audit)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO incident_audit(incident_id, at, actor, action, detail)
                VALUES(@incident, @at, @actor, @action, @detail)
                """;
            cmd.Parameters.AddWithValue("@incident", incident.Id);
            cmd.Parameters.AddWithValue("@at", Iso(audit.At));
            cmd.Parameters.AddWithValue("@actor", string.IsNullOrWhiteSpace(audit.Actor) ? "system" : audit.Actor);
            cmd.Parameters.AddWithValue("@action", audit.Action ?? string.Empty);
            cmd.Parameters.AddWithValue("@detail", audit.Detail ?? string.Empty);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task EnsureExclusiveOwnerAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string table,
        string keyColumn,
        object keyValue,
        string expectedIncidentId,
        string subject,
        CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT incident_id FROM {table} WHERE {keyColumn} = @key LIMIT 1";
        cmd.Parameters.AddWithValue("@key", keyValue);
        var owner = (string?)await cmd.ExecuteScalarAsync(ct);
        if (string.Equals(owner, expectedIncidentId, StringComparison.Ordinal)) return;

        throw new InvalidOperationException(
            owner is null
                ? $"{subject} could not be linked to incident {expectedIncidentId}."
                : $"{subject} already belongs to incident {owner}; it cannot also belong to {expectedIncidentId}.");
    }

    private async Task PopulateRelationsAsync(Incident incident, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT alarm_id FROM incident_alarm_links WHERE incident_id = @id ORDER BY alarm_id";
            cmd.Parameters.AddWithValue("@id", incident.Id);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) incident.AlarmIds.Add(reader.GetInt64(0));
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT work_order_id FROM incident_work_order_links WHERE incident_id = @id ORDER BY rowid";
            cmd.Parameters.AddWithValue("@id", incident.Id);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) incident.WorkOrderIds.Add(reader.GetString(0));
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT at, actor, action, detail FROM incident_audit WHERE incident_id = @id ORDER BY at, id";
            cmd.Parameters.AddWithValue("@id", incident.Id);
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var detail = reader.IsDBNull(3) ? null : reader.GetString(3);
                incident.Audit.Add(new(Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2),
                    string.IsNullOrWhiteSpace(detail) ? null : detail));
            }
        }
    }

    private static Incident MapBase(SqliteDataReader reader)
    {
        var stateText = reader.GetString(3);
        if (!Enum.TryParse<IncidentState>(stateText, true, out var state)) state = IncidentState.Open;
        return new Incident
        {
            Id = reader.GetString(0),
            Title = reader.GetString(1),
            Description = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
            State = state,
            AssetId = reader.IsDBNull(4) ? null : reader.GetString(4),
            RootCause = reader.IsDBNull(5) ? null : reader.GetString(5),
            Resolution = reader.IsDBNull(6) ? null : reader.GetString(6),
            DowntimeCategory = reader.IsDBNull(7) ? null : reader.GetString(7),
            CreatedAt = Parse(reader.GetString(8)),
            UpdatedAt = Parse(reader.GetString(9)),
            ResolvedAt = reader.IsDBNull(10) ? null : Parse(reader.GetString(10)),
            ClosedAt = reader.IsDBNull(11) ? null : Parse(reader.GetString(11)),
            AlarmIds = [],
            WorkOrderIds = [],
            Audit = [],
        };
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);
    private static string? Iso(DateTimeOffset? value) => value?.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
