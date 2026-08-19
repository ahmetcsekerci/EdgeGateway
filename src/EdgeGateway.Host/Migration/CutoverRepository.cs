using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Migration;

public sealed class CutoverRepository(ISqliteConnectionFactory factory)
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS migration_cutovers (
            id TEXT PRIMARY KEY,
            migration_project_id TEXT NOT NULL,
            state TEXT NOT NULL,
            responsible_engineer TEXT NOT NULL,
            change_ticket TEXT NOT NULL,
            planned_window_start_utc TEXT NOT NULL,
            planned_window_end_utc TEXT NOT NULL,
            external_authority_transfer_procedure TEXT NOT NULL,
            rollback_plan TEXT NOT NULL,
            approved_by TEXT NULL,
            approved_at_utc TEXT NULL,
            started_by TEXT NULL,
            started_at_utc TEXT NULL,
            authority_transfer_confirmed_by TEXT NULL,
            authority_transfer_confirmed_at_utc TEXT NULL,
            authority_transfer_note TEXT NULL,
            accepted_by TEXT NULL,
            accepted_at_utc TEXT NULL,
            rolled_back_by TEXT NULL,
            rolled_back_at_utc TEXT NULL,
            rollback_reason TEXT NULL,
            latest_evidence_json TEXT NULL,
            approval_evidence_json TEXT NULL,
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            FOREIGN KEY(migration_project_id) REFERENCES migration_projects(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_migration_cutovers_project
            ON migration_cutovers(migration_project_id, created_at_utc DESC);
        CREATE INDEX IF NOT EXISTS IX_migration_cutovers_state
            ON migration_cutovers(state, updated_at_utc DESC);

        CREATE TABLE IF NOT EXISTS migration_cutover_checklist (
            cutover_id TEXT NOT NULL,
            id TEXT NOT NULL,
            phase TEXT NOT NULL,
            title TEXT NOT NULL,
            required INTEGER NOT NULL DEFAULT 1,
            completed INTEGER NOT NULL DEFAULT 0,
            completed_by TEXT NULL,
            completed_at_utc TEXT NULL,
            note TEXT NULL,
            PRIMARY KEY(cutover_id, id),
            FOREIGN KEY(cutover_id) REFERENCES migration_cutovers(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_migration_cutover_checklist_phase
            ON migration_cutover_checklist(cutover_id, phase, completed);

        CREATE TABLE IF NOT EXISTS migration_cutover_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            cutover_id TEXT NOT NULL,
            at_utc TEXT NOT NULL,
            actor TEXT NOT NULL,
            action TEXT NOT NULL,
            from_state TEXT NOT NULL,
            to_state TEXT NOT NULL,
            detail TEXT NOT NULL,
            FOREIGN KEY(cutover_id) REFERENCES migration_cutovers(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_migration_cutover_events_cutover
            ON migration_cutover_events(cutover_id, id);
        """;

    public void EnsureSchema()
    {
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
    }

    public async Task<CutoverPlan?> GetLatestForProjectAsync(string projectId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM migration_cutovers WHERE migration_project_id=@project ORDER BY created_at_utc DESC LIMIT 1";
        command.Parameters.AddWithValue("@project", projectId);
        using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var plan = ReadPlan(reader);
        plan.Checklist = await GetChecklistAsync(plan.Id, ct);
        return plan;
    }

    public async Task<CutoverPlan?> GetAsync(string cutoverId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM migration_cutovers WHERE id=@id";
        command.Parameters.AddWithValue("@id", cutoverId);
        using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var plan = ReadPlan(reader);
        plan.Checklist = await GetChecklistAsync(plan.Id, ct);
        return plan;
    }

    public async Task<CutoverPlan> CreateAsync(CutoverPlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var tx = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO migration_cutovers(
                    id,migration_project_id,state,responsible_engineer,change_ticket,
                    planned_window_start_utc,planned_window_end_utc,
                    external_authority_transfer_procedure,rollback_plan,
                    approved_by,approved_at_utc,started_by,started_at_utc,
                    authority_transfer_confirmed_by,authority_transfer_confirmed_at_utc,authority_transfer_note,
                    accepted_by,accepted_at_utc,rolled_back_by,rolled_back_at_utc,rollback_reason,
                    latest_evidence_json,approval_evidence_json,created_at_utc,updated_at_utc)
                VALUES(
                    @id,@project,@state,@engineer,@ticket,@start,@end,@procedure,@rollback,
                    NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,NULL,
                    @latest,NULL,@created,@updated)
                """;
            BindPlan(command, plan);
            await command.ExecuteNonQueryAsync(ct);
        }
        foreach (var item in plan.Checklist)
            await UpsertChecklistAsync(connection, tx, item, ct);
        tx.Commit();
        return (await GetAsync(plan.Id, ct))!;
    }

    public async Task<CutoverPlan> SaveAsync(CutoverPlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE migration_cutovers SET
                state=@state,
                responsible_engineer=@engineer,
                change_ticket=@ticket,
                planned_window_start_utc=@start,
                planned_window_end_utc=@end,
                external_authority_transfer_procedure=@procedure,
                rollback_plan=@rollback,
                approved_by=@approvedBy,
                approved_at_utc=@approvedAt,
                started_by=@startedBy,
                started_at_utc=@startedAt,
                authority_transfer_confirmed_by=@authorityBy,
                authority_transfer_confirmed_at_utc=@authorityAt,
                authority_transfer_note=@authorityNote,
                accepted_by=@acceptedBy,
                accepted_at_utc=@acceptedAt,
                rolled_back_by=@rolledBackBy,
                rolled_back_at_utc=@rolledBackAt,
                rollback_reason=@rollbackReason,
                latest_evidence_json=@latest,
                approval_evidence_json=@approval,
                updated_at_utc=@updated
            WHERE id=@id
            """;
        BindPlan(command, plan);
        var count = await command.ExecuteNonQueryAsync(ct);
        if (count != 1) throw new KeyNotFoundException($"Cutover '{plan.Id}' was not found.");
        return (await GetAsync(plan.Id, ct))!;
    }

    public async Task<CutoverChecklistItem> SaveChecklistAsync(CutoverChecklistItem item, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var tx = connection.BeginTransaction();
        await UpsertChecklistAsync(connection, tx, item, ct);
        tx.Commit();
        return (await GetChecklistAsync(item.CutoverId, ct)).First(x => x.Id == item.Id);
    }

    public async Task<List<CutoverChecklistItem>> GetChecklistAsync(string cutoverId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,cutover_id,phase,title,required,completed,completed_by,completed_at_utc,note FROM migration_cutover_checklist WHERE cutover_id=@id ORDER BY CASE phase WHEN 'PreCutover' THEN 0 ELSE 1 END,id";
        command.Parameters.AddWithValue("@id", cutoverId);
        using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<CutoverChecklistItem>();
        while (await reader.ReadAsync(ct))
        {
            result.Add(new CutoverChecklistItem
            {
                Id = reader.GetString(0),
                CutoverId = reader.GetString(1),
                Phase = Enum.Parse<CutoverChecklistPhase>(reader.GetString(2), ignoreCase: false),
                Title = reader.GetString(3),
                Required = reader.GetInt64(4) != 0,
                Completed = reader.GetInt64(5) != 0,
                CompletedBy = reader.IsDBNull(6) ? null : reader.GetString(6),
                CompletedAtUtc = reader.IsDBNull(7) ? null : ParseTime(reader.GetString(7)),
                Note = reader.IsDBNull(8) ? null : reader.GetString(8),
            });
        }
        return result;
    }

    public async Task<CutoverEvent> AppendEventAsync(CutoverEvent evt, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO migration_cutover_events(cutover_id,at_utc,actor,action,from_state,to_state,detail) VALUES(@cutover,@at,@actor,@action,@from,@to,@detail); SELECT last_insert_rowid();";
        command.Parameters.AddWithValue("@cutover", evt.CutoverId);
        command.Parameters.AddWithValue("@at", evt.AtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@actor", evt.Actor);
        command.Parameters.AddWithValue("@action", evt.Action);
        command.Parameters.AddWithValue("@from", evt.FromState);
        command.Parameters.AddWithValue("@to", evt.ToState);
        command.Parameters.AddWithValue("@detail", evt.Detail);
        evt.Id = Convert.ToInt64(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        return evt;
    }

    public async Task<List<CutoverEvent>> GetEventsAsync(string cutoverId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,cutover_id,at_utc,actor,action,from_state,to_state,detail FROM migration_cutover_events WHERE cutover_id=@id ORDER BY id";
        command.Parameters.AddWithValue("@id", cutoverId);
        using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<CutoverEvent>();
        while (await reader.ReadAsync(ct))
        {
            result.Add(new CutoverEvent
            {
                Id = reader.GetInt64(0),
                CutoverId = reader.GetString(1),
                AtUtc = ParseTime(reader.GetString(2)),
                Actor = reader.GetString(3),
                Action = reader.GetString(4),
                FromState = reader.GetString(5),
                ToState = reader.GetString(6),
                Detail = reader.GetString(7),
            });
        }
        return result;
    }

    private static async Task UpsertChecklistAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        CutoverChecklistItem item,
        CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO migration_cutover_checklist(cutover_id,id,phase,title,required,completed,completed_by,completed_at_utc,note)
            VALUES(@cutover,@id,@phase,@title,@required,@completed,@by,@at,@note)
            ON CONFLICT(cutover_id,id) DO UPDATE SET
                phase=excluded.phase,title=excluded.title,required=excluded.required,
                completed=excluded.completed,completed_by=excluded.completed_by,
                completed_at_utc=excluded.completed_at_utc,note=excluded.note
            """;
        command.Parameters.AddWithValue("@cutover", item.CutoverId);
        command.Parameters.AddWithValue("@id", item.Id);
        command.Parameters.AddWithValue("@phase", item.Phase.ToString());
        command.Parameters.AddWithValue("@title", item.Title);
        command.Parameters.AddWithValue("@required", item.Required ? 1 : 0);
        command.Parameters.AddWithValue("@completed", item.Completed ? 1 : 0);
        command.Parameters.AddWithValue("@by", (object?)item.CompletedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@at", item.CompletedAtUtc is null ? DBNull.Value : item.CompletedAtUtc.Value.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@note", (object?)item.Note ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static CutoverPlan ReadPlan(SqliteDataReader reader)
    {
        var plan = new CutoverPlan
        {
            Id = reader.GetString(reader.GetOrdinal("id")),
            MigrationProjectId = reader.GetString(reader.GetOrdinal("migration_project_id")),
            State = Enum.Parse<CutoverState>(reader.GetString(reader.GetOrdinal("state")), ignoreCase: false),
            ResponsibleEngineer = reader.GetString(reader.GetOrdinal("responsible_engineer")),
            ChangeTicket = reader.GetString(reader.GetOrdinal("change_ticket")),
            PlannedWindowStartUtc = ParseTime(reader.GetString(reader.GetOrdinal("planned_window_start_utc"))),
            PlannedWindowEndUtc = ParseTime(reader.GetString(reader.GetOrdinal("planned_window_end_utc"))),
            ExternalAuthorityTransferProcedure = reader.GetString(reader.GetOrdinal("external_authority_transfer_procedure")),
            RollbackPlan = reader.GetString(reader.GetOrdinal("rollback_plan")),
            CreatedAtUtc = ParseTime(reader.GetString(reader.GetOrdinal("created_at_utc"))),
            UpdatedAtUtc = ParseTime(reader.GetString(reader.GetOrdinal("updated_at_utc"))),
        };
        plan.ApprovedBy = Text(reader, "approved_by");
        plan.ApprovedAtUtc = Time(reader, "approved_at_utc");
        plan.StartedBy = Text(reader, "started_by");
        plan.StartedAtUtc = Time(reader, "started_at_utc");
        plan.AuthorityTransferConfirmedBy = Text(reader, "authority_transfer_confirmed_by");
        plan.AuthorityTransferConfirmedAtUtc = Time(reader, "authority_transfer_confirmed_at_utc");
        plan.AuthorityTransferNote = Text(reader, "authority_transfer_note");
        plan.AcceptedBy = Text(reader, "accepted_by");
        plan.AcceptedAtUtc = Time(reader, "accepted_at_utc");
        plan.RolledBackBy = Text(reader, "rolled_back_by");
        plan.RolledBackAtUtc = Time(reader, "rolled_back_at_utc");
        plan.RollbackReason = Text(reader, "rollback_reason");
        plan.LatestEvidence = Evidence(reader, "latest_evidence_json");
        plan.ApprovalEvidence = Evidence(reader, "approval_evidence_json");
        return plan;
    }

    private static void BindPlan(SqliteCommand command, CutoverPlan plan)
    {
        command.Parameters.AddWithValue("@id", plan.Id);
        command.Parameters.AddWithValue("@project", plan.MigrationProjectId);
        command.Parameters.AddWithValue("@state", plan.State.ToString());
        command.Parameters.AddWithValue("@engineer", plan.ResponsibleEngineer);
        command.Parameters.AddWithValue("@ticket", plan.ChangeTicket);
        command.Parameters.AddWithValue("@start", plan.PlannedWindowStartUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@end", plan.PlannedWindowEndUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@procedure", plan.ExternalAuthorityTransferProcedure);
        command.Parameters.AddWithValue("@rollback", plan.RollbackPlan);
        command.Parameters.AddWithValue("@approvedBy", (object?)plan.ApprovedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@approvedAt", Format(plan.ApprovedAtUtc));
        command.Parameters.AddWithValue("@startedBy", (object?)plan.StartedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@startedAt", Format(plan.StartedAtUtc));
        command.Parameters.AddWithValue("@authorityBy", (object?)plan.AuthorityTransferConfirmedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@authorityAt", Format(plan.AuthorityTransferConfirmedAtUtc));
        command.Parameters.AddWithValue("@authorityNote", (object?)plan.AuthorityTransferNote ?? DBNull.Value);
        command.Parameters.AddWithValue("@acceptedBy", (object?)plan.AcceptedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@acceptedAt", Format(plan.AcceptedAtUtc));
        command.Parameters.AddWithValue("@rolledBackBy", (object?)plan.RolledBackBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@rolledBackAt", Format(plan.RolledBackAtUtc));
        command.Parameters.AddWithValue("@rollbackReason", (object?)plan.RollbackReason ?? DBNull.Value);
        command.Parameters.AddWithValue("@latest", SerializeEvidence(plan.LatestEvidence));
        command.Parameters.AddWithValue("@approval", SerializeEvidence(plan.ApprovalEvidence));
        command.Parameters.AddWithValue("@created", plan.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", plan.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
    }

    private static object SerializeEvidence(CutoverEvidenceSnapshot? value) =>
        value is null
            ? DBNull.Value
            : JsonSerializer.Serialize(value, CutoverStorageJsonContext.Default.CutoverEvidenceSnapshot);

    private static CutoverEvidenceSnapshot? Evidence(SqliteDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        if (reader.IsDBNull(ordinal)) return null;
        return JsonSerializer.Deserialize(
            reader.GetString(ordinal),
            CutoverStorageJsonContext.Default.CutoverEvidenceSnapshot);
    }

    private static string? Text(SqliteDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateTimeOffset? Time(SqliteDataReader reader, string name)
    {
        var value = Text(reader, name);
        return value is null ? null : ParseTime(value);
    }

    private static object Format(DateTimeOffset? value) =>
        value is null ? DBNull.Value : value.Value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CutoverEvidenceSnapshot))]
internal sealed partial class CutoverStorageJsonContext : JsonSerializerContext;
