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
        "id, username, password_hash, full_name, role, enabled, security_version, " +
        "email, phone, manager_id, receive_alarm_emails, last_login, created_at";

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
            INSERT INTO users
                (username, password_hash, full_name, role, enabled,
                 email, phone, manager_id, receive_alarm_emails, last_login, created_at)
            VALUES
                (@username, @hash, @full, @role, @enabled,
                 @email, @phone, @manager, @recv, @last, @created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@username", user.Username);
        cmd.Parameters.AddWithValue("@hash", user.PasswordHash);
        cmd.Parameters.AddWithValue("@full", user.FullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@role", user.Role);
        cmd.Parameters.AddWithValue("@enabled", user.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@email", user.Email ?? string.Empty);
        cmd.Parameters.AddWithValue("@phone", (object?)user.Phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@manager", (object?)user.ManagerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@recv", user.ReceiveAlarmEmails ? 1 : 0);
        cmd.Parameters.AddWithValue("@last",
            user.LastLogin.HasValue ? user.LastLogin.Value.ToString("O", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("@created",
            (user.CreatedAt == default ? DateTimeOffset.UtcNow : user.CreatedAt).ToString("O", CultureInfo.InvariantCulture));

        var id = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt64(id ?? 0L, CultureInfo.InvariantCulture);
    }

    public async Task<bool> UpdateAsync(
        long id, string fullName, string role, bool enabled,
        string email, string? phone, long? managerId, bool receiveAlarmEmails,
        CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE users SET
                full_name = @full,
                role = @role,
                enabled = @enabled,
                email = @email,
                phone = @phone,
                manager_id = @manager,
                receive_alarm_emails = @recv
            WHERE id = @id
            """;
        cmd.Parameters.AddWithValue("@full", fullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@email", email ?? string.Empty);
        cmd.Parameters.AddWithValue("@phone", (object?)phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@manager", (object?)managerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@recv", receiveAlarmEmails ? 1 : 0);
        cmd.Parameters.AddWithValue("@id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<bool> UpdateWithAdminInvariantAsync(
        long id, string fullName, string role, bool enabled,
        string email, string? phone, long? managerId, bool receiveAlarmEmails,
        CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE users SET
                full_name = @full, role = @role, enabled = @enabled,
                email = @email, phone = @phone, manager_id = @manager,
                receive_alarm_emails = @recv,
                security_version = security_version + 1
            WHERE id = @id
              AND (
                NOT (role = 'admin' AND enabled = 1 AND NOT (@role = 'admin' AND @enabled = 1))
                OR EXISTS (SELECT 1 FROM users other
                           WHERE other.id <> @id AND other.role = 'admin' AND other.enabled = 1)
              )
            """;
        AddProfileParameters(cmd, id, fullName, role, enabled, email, phone, managerId, receiveAlarmEmails);
        var changed = await cmd.ExecuteNonQueryAsync(ct) > 0;
        transaction.Commit();
        return changed;
    }

    public async Task<bool> SetPasswordHashAsync(long id, string passwordHash, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE users SET password_hash = @hash, security_version = security_version + 1 WHERE id = @id";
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

    public async Task<bool> DeleteWithAdminInvariantAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            DELETE FROM users
            WHERE id = @id
              AND (
                NOT (role = 'admin' AND enabled = 1)
                OR EXISTS (SELECT 1 FROM users other
                           WHERE other.id <> @id AND other.role = 'admin' AND other.enabled = 1)
              )
            """;
        cmd.Parameters.AddWithValue("@id", id);
        var changed = await cmd.ExecuteNonQueryAsync(ct) > 0;
        transaction.Commit();
        return changed;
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
        SecurityVersion = r.GetInt64(6),
        Email = r.IsDBNull(7) ? string.Empty : r.GetString(7),
        Phone = r.IsDBNull(8) ? null : r.GetString(8),
        ManagerId = r.IsDBNull(9) ? null : r.GetInt64(9),
        ReceiveAlarmEmails = r.IsDBNull(10) || r.GetInt64(10) != 0,
        LastLogin = r.IsDBNull(11)
            ? null
            : DateTimeOffset.Parse(r.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        CreatedAt = DateTimeOffset.Parse(r.GetString(12), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
    };

    private static void AddProfileParameters(
        SqliteCommand cmd, long id, string fullName, string role, bool enabled,
        string email, string? phone, long? managerId, bool receiveAlarmEmails)
    {
        cmd.Parameters.AddWithValue("@full", fullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@email", email ?? string.Empty);
        cmd.Parameters.AddWithValue("@phone", (object?)phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@manager", (object?)managerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@recv", receiveAlarmEmails ? 1 : 0);
        cmd.Parameters.AddWithValue("@id", id);
    }

    /// <inheritdoc />
    public async Task<List<string>> GetNotificationRecipientsAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT email FROM users
            WHERE enabled = 1 AND receive_alarm_emails = 1
              AND email IS NOT NULL AND TRIM(email) <> ''
            """;

        var list = new List<string>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            if (!reader.IsDBNull(0))
            {
                var email = reader.GetString(0).Trim();
                if (email.Length > 0)
                {
                    list.Add(email);
                }
            }
        }
        return list;
    }
}
