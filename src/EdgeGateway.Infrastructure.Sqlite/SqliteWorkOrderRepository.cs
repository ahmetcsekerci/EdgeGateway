using System.Globalization;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>work_orders</c> tablosu üzerinde bakım iş emirlerini yöneten depo.
/// Ham ADO.NET (Dapper.AOT'un TEXT→DateTimeOffset kısıtı olmadan).
/// </summary>
public sealed class SqliteWorkOrderRepository : IWorkOrderRepository
{
    private const string Columns =
        "id, title, description, priority, status, assigned_to_user_id, " +
        "triggered_by_alarm_id, alarm_rule_id, resolution_notes, due_date, created_at, updated_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteWorkOrderRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<WorkOrder>> GetAllAsync(
        string? status = null,
        string? priority = null,
        string? assignedTo = null,
        CancellationToken ct = default)
    {
        var sql = new StringBuilder($"SELECT {Columns} FROM work_orders");
        var where = new List<string>();

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();

        if (!string.IsNullOrWhiteSpace(status))
        {
            where.Add("status = @status");
            cmd.Parameters.AddWithValue("@status", status);
        }
        if (!string.IsNullOrWhiteSpace(priority))
        {
            where.Add("priority = @priority");
            cmd.Parameters.AddWithValue("@priority", priority);
        }
        if (!string.IsNullOrWhiteSpace(assignedTo))
        {
            where.Add("assigned_to_user_id = @assigned COLLATE NOCASE");
            cmd.Parameters.AddWithValue("@assigned", assignedTo);
        }

        if (where.Count > 0) sql.Append(" WHERE ").Append(string.Join(" AND ", where));
        sql.Append(" ORDER BY created_at DESC");
        cmd.CommandText = sql.ToString();

        var list = new List<WorkOrder>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<WorkOrder?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM work_orders WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<WorkOrder> CreateAsync(WorkOrder o, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(o.Id)) o.Id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        if (o.CreatedAt == default) o.CreatedAt = now;
        o.UpdatedAt = now;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO work_orders
                (id, title, description, priority, status, assigned_to_user_id,
                 triggered_by_alarm_id, alarm_rule_id, resolution_notes, due_date, created_at, updated_at)
            VALUES
                (@id, @title, @desc, @priority, @status, @assigned,
                 @alarm, @alarm_rule, @notes, @due, @created, @updated)
            """;
        Bind(cmd, o);
        await cmd.ExecuteNonQueryAsync(ct);
        return o;
    }

    public async Task<WorkOrder?> UpdateAsync(WorkOrder o, CancellationToken ct = default)
    {
        o.UpdatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE work_orders SET
                title = @title,
                description = @desc,
                priority = @priority,
                status = @status,
                assigned_to_user_id = @assigned,
                resolution_notes = @notes,
                due_date = @due,
                updated_at = @updated
            WHERE id = @id
            """;
        Bind(cmd, o);
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows > 0 ? await GetByIdAsync(o.Id, ct) : null;
    }

    /// <inheritdoc />
    public async Task<WorkOrder?> FindActiveByAlarmIdAsync(string triggeredByAlarmId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns} FROM work_orders
            WHERE triggered_by_alarm_id = @AlarmId
              AND status IN ('Open', 'InProgress', 'PendingApproval')
            ORDER BY created_at DESC LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@AlarmId", triggeredByAlarmId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    /// <inheritdoc />
    public async Task<WorkOrder?> FindActiveByRuleIdAsync(string alarmRuleId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {Columns} FROM work_orders
            WHERE alarm_rule_id = @RuleId
              AND status IN ('Open', 'InProgress', 'PendingApproval')
            ORDER BY created_at DESC LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@RuleId", alarmRuleId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM work_orders WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private static void Bind(SqliteCommand cmd, WorkOrder o)
    {
        cmd.Parameters.AddWithValue("@id", o.Id);
        cmd.Parameters.AddWithValue("@title", o.Title ?? string.Empty);
        cmd.Parameters.AddWithValue("@desc", o.Description ?? string.Empty);
        cmd.Parameters.AddWithValue("@priority", o.Priority);
        cmd.Parameters.AddWithValue("@status", o.Status);
        cmd.Parameters.AddWithValue("@assigned", (object?)o.AssignedToUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@alarm", (object?)o.TriggeredByAlarmId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@alarm_rule", (object?)o.AlarmRuleId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@notes", (object?)o.ResolutionNotes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@due", (object?)Iso(o.DueDate) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created", Iso(o.CreatedAt)!);
        cmd.Parameters.AddWithValue("@updated", Iso(o.UpdatedAt)!);
    }

    private static string? Iso(DateTimeOffset? v) =>
        v?.ToString("O", CultureInfo.InvariantCulture);

    private static WorkOrder Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        Description = r.IsDBNull(2) ? string.Empty : r.GetString(2),
        Priority = r.GetString(3),
        Status = r.GetString(4),
        AssignedToUserId = r.IsDBNull(5) ? null : r.GetString(5),
        TriggeredByAlarmId = r.IsDBNull(6) ? null : r.GetString(6),
        AlarmRuleId = r.IsDBNull(7) ? null : r.GetString(7),
        ResolutionNotes = r.IsDBNull(8) ? null : r.GetString(8),
        DueDate = r.IsDBNull(9) ? null : Parse(r.GetString(9)),
        CreatedAt = Parse(r.GetString(10)),
        UpdatedAt = Parse(r.GetString(11)),
    };

    private static DateTimeOffset Parse(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
