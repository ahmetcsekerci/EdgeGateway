using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary><c>notifications</c> tablosu — kullanıcı başına uygulama-içi bildirimler.</summary>
public sealed class SqliteNotificationRepository : INotificationRepository
{
    private const string Columns =
        "id, user_id, title, message, type, is_acknowledged, created_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteNotificationRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<Notification>> GetForUserAsync(
        string userId, int limit = 50, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT {Columns} FROM notifications WHERE user_id = @u COLLATE NOCASE " +
            $"ORDER BY created_at DESC LIMIT @lim";
        cmd.Parameters.AddWithValue("@u", userId);
        cmd.Parameters.AddWithValue("@lim", Math.Clamp(limit, 1, 200));

        var list = new List<Notification>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<int> CountUnreadAsync(string userId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT COUNT(*) FROM notifications WHERE user_id = @u COLLATE NOCASE AND is_acknowledged = 0";
        cmd.Parameters.AddWithValue("@u", userId);
        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(result ?? 0, CultureInfo.InvariantCulture);
    }

    public async Task AddAsync(Notification n, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(n.Id)) n.Id = Guid.NewGuid().ToString("N");
        if (n.CreatedAt == default) n.CreatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO notifications (id, user_id, title, message, type, is_acknowledged, created_at)
            VALUES (@id, @u, @title, @msg, @type, @ack, @created)
            """;
        cmd.Parameters.AddWithValue("@id", n.Id);
        cmd.Parameters.AddWithValue("@u", n.UserId);
        cmd.Parameters.AddWithValue("@title", n.Title ?? string.Empty);
        cmd.Parameters.AddWithValue("@msg", n.Message ?? string.Empty);
        cmd.Parameters.AddWithValue("@type", n.Type);
        cmd.Parameters.AddWithValue("@ack", n.IsAcknowledged ? 1 : 0);
        cmd.Parameters.AddWithValue("@created", n.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> AcknowledgeAsync(string id, string userId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE notifications SET is_acknowledged = 1 WHERE id = @id AND user_id = @u COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@u", userId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<int> AcknowledgeAllAsync(string userId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE notifications SET is_acknowledged = 1 WHERE user_id = @u COLLATE NOCASE AND is_acknowledged = 0";
        cmd.Parameters.AddWithValue("@u", userId);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static Notification Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        UserId = r.GetString(1),
        Title = r.GetString(2),
        Message = r.IsDBNull(3) ? string.Empty : r.GetString(3),
        Type = r.GetString(4),
        IsAcknowledged = r.GetInt64(5) != 0,
        CreatedAt = DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
