using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>users</c> tablosu üzerinde kullanıcı hesaplarını yöneten depo. Ham ADO.NET
/// kullanır (Dapper.AOT'un TEXT→DateTimeOffset kısıtı olmadan). Parola özetleri
/// yalnızca burada okunur/yazılır; DTO'lara asla sızmaz.
/// </summary>
public sealed class SqliteUserRepository : IUserRepository
{
    private const string Columns =
        "id, username, password_hash, full_name, role, enabled, last_login, created_at";

    private readonly ISqliteConnectionFactory _db;

    public SqliteUserRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<List<UserAccount>> GetAllAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM users ORDER BY username";

        var list = new List<UserAccount>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(Map(reader));
        }
        return list;
    }

    public async Task<UserAccount?> GetByIdAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM users WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<UserAccount?> GetByUsernameAsync(string username, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM users WHERE username = @u COLLATE NOCASE";
        cmd.Parameters.AddWithValue("@u", username);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Map(reader) : null;
    }

    public async Task<long> CountAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM users";
        var result = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(result ?? 0L, CultureInfo.InvariantCulture);
    }

    public async Task<long> CreateAsync(UserAccount user, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO users (username, password_hash, full_name, role, enabled, last_login, created_at)
            VALUES (@username, @hash, @full, @role, @enabled, @last, @created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@username", user.Username);
        cmd.Parameters.AddWithValue("@hash", user.PasswordHash);
        cmd.Parameters.AddWithValue("@full", user.FullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@role", user.Role);
        cmd.Parameters.AddWithValue("@enabled", user.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@last",
            user.LastLogin.HasValue ? user.LastLogin.Value.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@created",
            (user.CreatedAt == default ? DateTimeOffset.UtcNow : user.CreatedAt).ToString("O", CultureInfo.InvariantCulture));

        var id = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(id ?? 0L, CultureInfo.InvariantCulture);
    }

    public async Task<bool> UpdateAsync(
        long id, string fullName, string role, bool enabled, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE users SET full_name = @full, role = @role, enabled = @enabled WHERE id = @id";
        cmd.Parameters.AddWithValue("@full", fullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> SetPasswordHashAsync(long id, string passwordHash, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE users SET password_hash = @hash WHERE id = @id";
        cmd.Parameters.AddWithValue("@hash", passwordHash);
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM users WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task TouchLastLoginAsync(long id, DateTimeOffset when, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE users SET last_login = @when WHERE id = @id";
        cmd.Parameters.AddWithValue("@when", when.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static UserAccount Map(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Username = r.GetString(1),
        PasswordHash = r.GetString(2),
        FullName = r.IsDBNull(3) ? string.Empty : r.GetString(3),
        Role = r.GetString(4),
        Enabled = r.GetInt64(5) != 0,
        LastLogin = r.IsDBNull(6)
            ? null
            : DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        CreatedAt = DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };
}
