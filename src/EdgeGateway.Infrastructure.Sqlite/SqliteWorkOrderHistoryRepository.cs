using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary><c>work_order_history</c> tablosu — iş emri zaman çizelgesi denetimi.</summary>
public sealed class SqliteWorkOrderHistoryRepository : IWorkOrderHistoryRepository
{
    private const string Columns =
        "id, work_order_id, actor_user_id, actor_name, action, from_status, to_status, comments, created_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteWorkOrderHistoryRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<WorkOrderHistory>> GetForWorkOrderAsync(
        string workOrderId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT {Columns} FROM work_order_history WHERE work_order_id = @wo ORDER BY created_at ASC";
        cmd.Parameters.AddWithValue("@wo", workOrderId);

        var list = new List<WorkOrderHistory>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task AddAsync(WorkOrderHistory e, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(e.Id)) e.Id = Guid.NewGuid().ToString("N");
        if (e.CreatedAt == default) e.CreatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO work_order_history
                (id, work_order_id, actor_user_id, actor_name, action, from_status, to_status, comments, created_at)
            VALUES
                (@id, @wo, @actor, @name, @action, @from, @to, @comments, @created)
            """;
        cmd.Parameters.AddWithValue("@id", e.Id);
        cmd.Parameters.AddWithValue("@wo", e.WorkOrderId);
        cmd.Parameters.AddWithValue("@actor", e.ActorUserId);
        cmd.Parameters.AddWithValue("@name", e.ActorName ?? string.Empty);
        cmd.Parameters.AddWithValue("@action", e.Action);
        cmd.Parameters.AddWithValue("@from", (object?)e.FromStatus ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@to", (object?)e.ToStatus ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@comments", (object?)e.Comments ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@created", e.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static WorkOrderHistory Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        WorkOrderId = r.GetString(1),
        ActorUserId = r.GetString(2),
        ActorName = r.IsDBNull(3) ? string.Empty : r.GetString(3),
        Action = r.GetString(4),
        FromStatus = r.IsDBNull(5) ? null : r.GetString(5),
        ToStatus = r.IsDBNull(6) ? null : r.GetString(6),
        Comments = r.IsDBNull(7) ? null : r.GetString(7),
        CreatedAt = DateTimeOffset.Parse(r.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
