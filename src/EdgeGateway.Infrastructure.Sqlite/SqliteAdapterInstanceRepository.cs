using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary><c>adapter_instances</c> tablosu — kalıcı çok-cihazlı adaptör tanımları.</summary>
public sealed class SqliteAdapterInstanceRepository : IAdapterInstanceRepository
{
    private const string Columns =
        "id, name, protocol, host, port, slave_id, polling_interval_ms, enabled, " +
        "security_policy, auth_mode, topic_filter, created_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteAdapterInstanceRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<AdapterInstanceRecord>> GetAllAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM adapter_instances ORDER BY created_at ASC";

        var list = new List<AdapterInstanceRecord>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Map(reader));
        return list;
    }

    public async Task<AdapterInstanceRecord?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM adapter_instances WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task UpsertAsync(AdapterInstanceRecord r, CancellationToken ct = default)
    {
        if (r.CreatedAt == default) r.CreatedAt = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO adapter_instances
                (id, name, protocol, host, port, slave_id, polling_interval_ms, enabled,
                 security_policy, auth_mode, topic_filter, created_at)
            VALUES
                (@id, @name, @protocol, @host, @port, @slave, @poll, @enabled,
                 @sec, @auth, @topic, @created)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                protocol = excluded.protocol,
                host = excluded.host,
                port = excluded.port,
                slave_id = excluded.slave_id,
                polling_interval_ms = excluded.polling_interval_ms,
                enabled = excluded.enabled,
                security_policy = excluded.security_policy,
                auth_mode = excluded.auth_mode,
                topic_filter = excluded.topic_filter
            """;
        cmd.Parameters.AddWithValue("@id", r.Id);
        cmd.Parameters.AddWithValue("@name", r.Name ?? string.Empty);
        cmd.Parameters.AddWithValue("@protocol", r.Protocol ?? string.Empty);
        cmd.Parameters.AddWithValue("@host", r.Host ?? string.Empty);
        cmd.Parameters.AddWithValue("@port", r.Port);
        cmd.Parameters.AddWithValue("@slave", r.SlaveId);
        cmd.Parameters.AddWithValue("@poll", r.PollingIntervalMs);
        cmd.Parameters.AddWithValue("@enabled", r.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@sec", r.SecurityPolicy ?? "None");
        cmd.Parameters.AddWithValue("@auth", r.AuthMode ?? "Anonymous");
        cmd.Parameters.AddWithValue("@topic", r.TopicFilter ?? string.Empty);
        cmd.Parameters.AddWithValue("@created", r.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM adapter_instances WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM adapter_instances";
        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(result ?? 0, CultureInfo.InvariantCulture);
    }

    private static AdapterInstanceRecord Map(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        Protocol = r.GetString(2),
        Host = r.GetString(3),
        Port = (int)r.GetInt64(4),
        SlaveId = (int)r.GetInt64(5),
        PollingIntervalMs = (int)r.GetInt64(6),
        Enabled = r.GetInt64(7) != 0,
        SecurityPolicy = r.GetString(8),
        AuthMode = r.GetString(9),
        TopicFilter = r.GetString(10),
        CreatedAt = DateTimeOffset.Parse(r.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
