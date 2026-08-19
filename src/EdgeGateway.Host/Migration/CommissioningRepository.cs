using System.Globalization;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Migration;

public sealed class CommissioningRepository(ISqliteConnectionFactory factory)
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS commissioning_projects(
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            site_id TEXT NOT NULL,
            migration_project_id TEXT NOT NULL,
            responsible_engineer TEXT NOT NULL,
            change_ticket TEXT NOT NULL,
            state TEXT NOT NULL,
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            commissioned_at_utc TEXT NULL,
            commissioned_by TEXT NULL,
            cancelled_by TEXT NULL,
            cancelled_at_utc TEXT NULL,
            cancellation_reason TEXT NULL,
            FOREIGN KEY(migration_project_id) REFERENCES migration_projects(id) ON DELETE RESTRICT
        );
        CREATE INDEX IF NOT EXISTS IX_commissioning_projects_site
            ON commissioning_projects(site_id, created_at_utc DESC);
        CREATE INDEX IF NOT EXISTS IX_commissioning_projects_migration
            ON commissioning_projects(migration_project_id, created_at_utc DESC);

        CREATE TABLE IF NOT EXISTS commissioning_checklist(
            project_id TEXT NOT NULL,
            id TEXT NOT NULL,
            phase TEXT NOT NULL,
            title TEXT NOT NULL,
            required INTEGER NOT NULL DEFAULT 1,
            completed INTEGER NOT NULL DEFAULT 0,
            completed_by TEXT NULL,
            completed_at_utc TEXT NULL,
            note TEXT NULL,
            PRIMARY KEY(project_id,id),
            FOREIGN KEY(project_id) REFERENCES commissioning_projects(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_commissioning_checklist_phase
            ON commissioning_checklist(project_id,phase,completed);

        CREATE TABLE IF NOT EXISTS commissioning_events(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            project_id TEXT NOT NULL,
            at_utc TEXT NOT NULL,
            actor TEXT NOT NULL,
            action TEXT NOT NULL,
            detail TEXT NOT NULL,
            FOREIGN KEY(project_id) REFERENCES commissioning_projects(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_commissioning_events_project
            ON commissioning_events(project_id,id);
        """;

    public void EnsureSchema()
    {
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();
    }

    public async Task<List<CommissioningProject>> ListAsync(CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM commissioning_projects ORDER BY created_at_utc DESC";
        using var reader = await command.ExecuteReaderAsync(ct);
        var projects = new List<CommissioningProject>();
        while (await reader.ReadAsync(ct)) projects.Add(ReadProject(reader));
        foreach (var project in projects)
            project.Checklist = await GetChecklistAsync(project.Id, ct);
        return projects;
    }

    public async Task<CommissioningProject?> GetAsync(string id, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM commissioning_projects WHERE id=@id";
        command.Parameters.AddWithValue("@id", id);
        using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var project = ReadProject(reader);
        project.Checklist = await GetChecklistAsync(project.Id, ct);
        return project;
    }

    public async Task<CommissioningProject> CreateAsync(CommissioningProject project, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var tx = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = """
                INSERT INTO commissioning_projects(
                  id,name,site_id,migration_project_id,responsible_engineer,change_ticket,state,
                  created_at_utc,updated_at_utc,commissioned_at_utc,commissioned_by,
                  cancelled_by,cancelled_at_utc,cancellation_reason)
                VALUES(@id,@name,@site,@migration,@engineer,@ticket,@state,@created,@updated,NULL,NULL,NULL,NULL,NULL)
                """;
            BindProject(command, project);
            await command.ExecuteNonQueryAsync(ct);
        }
        foreach (var item in project.Checklist)
            await UpsertChecklistAsync(connection, tx, item, ct);
        tx.Commit();
        return (await GetAsync(project.Id, ct))!;
    }

    public async Task<CommissioningProject> SaveAsync(CommissioningProject project, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE commissioning_projects SET
              name=@name,site_id=@site,migration_project_id=@migration,
              responsible_engineer=@engineer,change_ticket=@ticket,state=@state,
              updated_at_utc=@updated,commissioned_at_utc=@commissionedAt,
              commissioned_by=@commissionedBy,cancelled_by=@cancelledBy,
              cancelled_at_utc=@cancelledAt,cancellation_reason=@cancellationReason
            WHERE id=@id
            """;
        BindProject(command, project);
        var count = await command.ExecuteNonQueryAsync(ct);
        if (count != 1) throw new KeyNotFoundException($"Commissioning project '{project.Id}' was not found.");
        return (await GetAsync(project.Id, ct))!;
    }

    public async Task<CommissioningChecklistItem> SaveChecklistAsync(
        CommissioningChecklistItem item,
        CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var tx = connection.BeginTransaction();
        await UpsertChecklistAsync(connection, tx, item, ct);
        tx.Commit();
        return (await GetChecklistAsync(item.ProjectId, ct)).First(x => x.Id == item.Id);
    }

    public async Task<List<CommissioningChecklistItem>> GetChecklistAsync(string projectId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,project_id,phase,title,required,completed,completed_by,completed_at_utc,note FROM commissioning_checklist WHERE project_id=@id ORDER BY CASE phase WHEN 'Fat' THEN 0 ELSE 1 END,id";
        command.Parameters.AddWithValue("@id", projectId);
        using var reader = await command.ExecuteReaderAsync(ct);
        var items = new List<CommissioningChecklistItem>();
        while (await reader.ReadAsync(ct))
        {
            items.Add(new CommissioningChecklistItem
            {
                Id = reader.GetString(0),
                ProjectId = reader.GetString(1),
                Phase = Enum.Parse<CommissioningChecklistPhase>(reader.GetString(2), ignoreCase: false),
                Title = reader.GetString(3),
                Required = reader.GetInt64(4) != 0,
                Completed = reader.GetInt64(5) != 0,
                CompletedBy = reader.IsDBNull(6) ? null : reader.GetString(6),
                CompletedAtUtc = reader.IsDBNull(7) ? null : ParseTime(reader.GetString(7)),
                Note = reader.IsDBNull(8) ? null : reader.GetString(8),
            });
        }
        return items;
    }

    public async Task AppendEventAsync(CommissioningEvent evt, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO commissioning_events(project_id,at_utc,actor,action,detail) VALUES(@project,@at,@actor,@action,@detail)";
        command.Parameters.AddWithValue("@project", evt.ProjectId);
        command.Parameters.AddWithValue("@at", evt.AtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@actor", evt.Actor);
        command.Parameters.AddWithValue("@action", evt.Action);
        command.Parameters.AddWithValue("@detail", evt.Detail);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<List<CommissioningEvent>> GetEventsAsync(string projectId, CancellationToken ct = default)
    {
        EnsureSchema();
        using var connection = factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,project_id,at_utc,actor,action,detail FROM commissioning_events WHERE project_id=@project ORDER BY id";
        command.Parameters.AddWithValue("@project", projectId);
        using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<CommissioningEvent>();
        while (await reader.ReadAsync(ct))
        {
            result.Add(new CommissioningEvent
            {
                Id = reader.GetInt64(0),
                ProjectId = reader.GetString(1),
                AtUtc = ParseTime(reader.GetString(2)),
                Actor = reader.GetString(3),
                Action = reader.GetString(4),
                Detail = reader.GetString(5),
            });
        }
        return result;
    }

    private static async Task UpsertChecklistAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        CommissioningChecklistItem item,
        CancellationToken ct)
    {
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO commissioning_checklist(project_id,id,phase,title,required,completed,completed_by,completed_at_utc,note)
            VALUES(@project,@id,@phase,@title,@required,@completed,@by,@at,@note)
            ON CONFLICT(project_id,id) DO UPDATE SET
              phase=excluded.phase,title=excluded.title,required=excluded.required,
              completed=excluded.completed,completed_by=excluded.completed_by,
              completed_at_utc=excluded.completed_at_utc,note=excluded.note
            """;
        command.Parameters.AddWithValue("@project", item.ProjectId);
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

    private static CommissioningProject ReadProject(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(reader.GetOrdinal("id")),
        Name = reader.GetString(reader.GetOrdinal("name")),
        SiteId = reader.GetString(reader.GetOrdinal("site_id")),
        MigrationProjectId = reader.GetString(reader.GetOrdinal("migration_project_id")),
        ResponsibleEngineer = reader.GetString(reader.GetOrdinal("responsible_engineer")),
        ChangeTicket = reader.GetString(reader.GetOrdinal("change_ticket")),
        State = Enum.Parse<CommissioningProjectState>(reader.GetString(reader.GetOrdinal("state")), ignoreCase: false),
        CreatedAtUtc = ParseTime(reader.GetString(reader.GetOrdinal("created_at_utc"))),
        UpdatedAtUtc = ParseTime(reader.GetString(reader.GetOrdinal("updated_at_utc"))),
        CommissionedAtUtc = NullableTime(reader, "commissioned_at_utc"),
        CommissionedBy = NullableText(reader, "commissioned_by"),
        CancelledBy = NullableText(reader, "cancelled_by"),
        CancelledAtUtc = NullableTime(reader, "cancelled_at_utc"),
        CancellationReason = NullableText(reader, "cancellation_reason"),
    };

    private static void BindProject(SqliteCommand command, CommissioningProject project)
    {
        command.Parameters.AddWithValue("@id", project.Id);
        command.Parameters.AddWithValue("@name", project.Name);
        command.Parameters.AddWithValue("@site", project.SiteId);
        command.Parameters.AddWithValue("@migration", project.MigrationProjectId);
        command.Parameters.AddWithValue("@engineer", project.ResponsibleEngineer);
        command.Parameters.AddWithValue("@ticket", project.ChangeTicket);
        command.Parameters.AddWithValue("@state", project.State.ToString());
        command.Parameters.AddWithValue("@created", project.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@updated", project.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@commissionedAt", Format(project.CommissionedAtUtc));
        command.Parameters.AddWithValue("@commissionedBy", (object?)project.CommissionedBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@cancelledBy", (object?)project.CancelledBy ?? DBNull.Value);
        command.Parameters.AddWithValue("@cancelledAt", Format(project.CancelledAtUtc));
        command.Parameters.AddWithValue("@cancellationReason", (object?)project.CancellationReason ?? DBNull.Value);
    }

    private static string? NullableText(SqliteDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static DateTimeOffset? NullableTime(SqliteDataReader reader, string name)
    {
        var value = NullableText(reader, name);
        return value is null ? null : ParseTime(value);
    }

    private static object Format(DateTimeOffset? value) =>
        value is null ? DBNull.Value : value.Value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
