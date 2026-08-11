using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Scada;

public sealed class TagWriteLog
{
    public long Id { get; set; }
    public string TagId { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public double? OldValue { get; set; }
    public double NewValue { get; set; }
    public string UserId { get; set; } = "operator";
    public string Status { get; set; } = "Success";
    public string? ErrorMessage { get; set; }
    public string? Reason { get; set; }
    public string PreviousHash { get; set; } = string.Empty;
    public string EntryHash { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
}

public sealed record ControlAuditVerification(bool Valid, long CheckedEntries, long? BrokenAtId);

public static class ControlAuditChain
{
    public static string Compute(string previousHash, string tagId, string nodeId, double? oldValue,
        double newValue, string userId, string status, string? error, string? reason, string timestamp)
    {
        var canonical = string.Join('\u001f', new[]
        {
            previousHash, tagId, nodeId,
            oldValue?.ToString("R", CultureInfo.InvariantCulture) ?? "",
            newValue.ToString("R", CultureInfo.InvariantCulture), userId, status,
            error ?? "", reason ?? "", timestamp
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}

public interface IControlAuditStore
{
    Task<long> AppendAsync(string tagId, string nodeId, double? oldValue, double newValue,
        string userId, string status, string? error, string? reason, CancellationToken ct);
    Task<List<TagWriteLog>> ReadAsync(string? tagId, int limit, CancellationToken ct);
    Task<ControlAuditVerification> VerifyAsync(CancellationToken ct);
}

/// <summary>Owns the durable, tamper-evident control audit ledger.</summary>
public sealed class SqliteControlAuditStore : IControlAuditStore
{
    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _appendGate = new(1, 1);
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    public SqliteControlAuditStore(ISqliteConnectionFactory db, ILogger logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<long> AppendAsync(string tagId, string nodeId, double? oldValue, double newValue,
        string userId, string status, string? error, string? reason, CancellationToken ct)
    {
        await _appendGate.WaitAsync(ct);
        try
        {
            await EnsureSchemaAsync(ct);
            using var conn = _db.CreateConnection();
            string previousHash;
            using (var previous = conn.CreateCommand())
            {
                previous.CommandText = "SELECT entry_hash FROM tag_write_logs ORDER BY id DESC LIMIT 1;";
                previousHash = Convert.ToString(await previous.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) ?? string.Empty;
            }

            var timestamp = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var entryHash = ControlAuditChain.Compute(previousHash, tagId, nodeId, oldValue, newValue,
                userId, status, error, reason, timestamp);

            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO tag_write_logs
                    (tag_id,node_id,old_value,new_value,user_id,status,error_message,reason,previous_hash,entry_hash,timestamp)
                VALUES (@TagId,@NodeId,@OldValue,@NewValue,@UserId,@Status,@Error,@Reason,@PreviousHash,@EntryHash,@Timestamp);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@TagId", tagId);
            cmd.Parameters.AddWithValue("@NodeId", nodeId ?? string.Empty);
            cmd.Parameters.AddWithValue("@OldValue", (object?)oldValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@NewValue", newValue);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@Error", (object?)error ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Reason", (object?)reason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@PreviousHash", previousHash);
            cmd.Parameters.AddWithValue("@EntryHash", entryHash);
            cmd.Parameters.AddWithValue("@Timestamp", timestamp);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex,
                "CONTROL AUDIT PERSISTENCE FAILED: {TagId}={Value} ({Status}). Command must fail closed.",
                tagId, newValue, status);
            throw new InvalidOperationException("Control audit persistence failed; command cannot proceed safely.", ex);
        }
        finally
        {
            _appendGate.Release();
        }
    }

    public async Task<List<TagWriteLog>> ReadAsync(string? tagId, int limit, CancellationToken ct)
    {
        await EnsureSchemaAsync(ct);
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        var where = string.IsNullOrWhiteSpace(tagId) ? "" : "WHERE tag_id = @TagId";
        cmd.CommandText = $"""
            SELECT id,tag_id,node_id,old_value,new_value,user_id,status,error_message,reason,previous_hash,entry_hash,timestamp
            FROM tag_write_logs {where} ORDER BY id DESC LIMIT {Math.Clamp(limit, 1, 2000)};
            """;
        if (!string.IsNullOrWhiteSpace(tagId)) cmd.Parameters.AddWithValue("@TagId", tagId);

        var logs = new List<TagWriteLog>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            logs.Add(new TagWriteLog
            {
                Id = reader.GetInt64(0), TagId = reader.GetString(1), NodeId = reader.GetString(2),
                OldValue = reader.IsDBNull(3) ? null : reader.GetDouble(3), NewValue = reader.GetDouble(4),
                UserId = reader.GetString(5), Status = reader.GetString(6), ErrorMessage = reader.IsDBNull(7) ? null : reader.GetString(7),
                Reason = reader.IsDBNull(8) ? null : reader.GetString(8), PreviousHash = reader.GetString(9), EntryHash = reader.GetString(10),
                Timestamp = DateTimeOffset.Parse(reader.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
            });
        }
        return logs;
    }

    public async Task<ControlAuditVerification> VerifyAsync(CancellationToken ct)
    {
        await EnsureSchemaAsync(ct);
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,tag_id,node_id,old_value,new_value,user_id,status,error_message,reason,previous_hash,entry_hash,timestamp FROM tag_write_logs ORDER BY id;";
        using var reader = await cmd.ExecuteReaderAsync(ct);
        string expectedPrevious = string.Empty;
        long checkedCount = 0;
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetInt64(0);
            var timestamp = reader.GetString(11);
            var storedPrevious = reader.GetString(9);
            var storedHash = reader.GetString(10);
            var computed = ControlAuditChain.Compute(expectedPrevious, reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetDouble(3), reader.GetDouble(4), reader.GetString(5), reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8), timestamp);
            checkedCount++;
            if (!string.Equals(storedPrevious, expectedPrevious, StringComparison.Ordinal)
                || !string.Equals(storedHash, computed, StringComparison.OrdinalIgnoreCase))
                return new ControlAuditVerification(false, checkedCount, id);
            expectedPrevious = storedHash;
        }
        return new ControlAuditVerification(true, checkedCount, null);
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(ct);
        try
        {
            if (_schemaReady) return;
            using var conn = _db.CreateConnection();
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var columnsCmd = conn.CreateCommand())
            {
                columnsCmd.CommandText = "SELECT name FROM pragma_table_info('tag_write_logs');";
                using var r = await columnsCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) columns.Add(r.GetString(0));
            }
            foreach (var migration in new[]
            {
                ("reason", "TEXT NULL"), ("previous_hash", "TEXT NOT NULL DEFAULT ''"), ("entry_hash", "TEXT NOT NULL DEFAULT ''")
            })
            {
                if (columns.Contains(migration.Item1)) continue;
                using var alter = conn.CreateCommand();
                alter.CommandText = $"ALTER TABLE tag_write_logs ADD COLUMN {migration.Item1} {migration.Item2};";
                await alter.ExecuteNonQueryAsync(ct);
            }
            _schemaReady = true;
        }
        finally { _schemaGate.Release(); }
    }
}

public interface IControlAccessPolicyService
{
    Task<string?> ValidateWriteAsync(string tagId, string user, CancellationToken ct);
}

/// <summary>Owns user/role, per-tag and area authorization for control commands.</summary>
public sealed class SqliteControlAccessPolicyService : IControlAccessPolicyService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly IUserRepository? _users;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    public SqliteControlAccessPolicyService(ISqliteConnectionFactory db, IUserRepository? users)
    {
        _db = db;
        _users = users;
    }

    public async Task<string?> ValidateWriteAsync(string tagId, string user, CancellationToken ct)
    {
        await EnsureSchemaAsync(ct);
        var role = RbacRoles.Operator;
        if (_users is not null)
        {
            var account = await _users.GetByUsernameAsync(user, ct);
            if (account is null || !account.Enabled) return "Kullanıcı hesabı bulunamadı veya devre dışı.";
            role = account.Role;
        }

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT area, minimum_role, allowed_users FROM tag_control_policies WHERE tag_id=@TagId;";
        cmd.Parameters.AddWithValue("@TagId", tagId);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return RbacRoles.ToLevel(role) >= RbacRoleLevel.Operator ? null : "Kontrol yazması için Operator rolü gerekir.";

        var area = reader.IsDBNull(0) ? "" : reader.GetString(0).Trim();
        var minimumRole = reader.IsDBNull(1) ? RbacRoles.Operator : reader.GetString(1);
        var allowedUsers = reader.IsDBNull(2) ? "" : reader.GetString(2);
        await reader.DisposeAsync();

        if (RbacRoles.ToLevel(role) < RbacRoles.ToLevel(minimumRole))
            return $"Bu etiket için en az '{minimumRole}' rolü gerekir.";
        if (RbacRoles.ToLevel(role) < RbacRoleLevel.Admin && !string.IsNullOrWhiteSpace(allowedUsers))
        {
            var allowed = allowedUsers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!allowed.Contains(user, StringComparer.OrdinalIgnoreCase)) return "Kullanıcı bu etiketi yazmak için izinli değil.";
        }
        if (RbacRoles.ToLevel(role) < RbacRoleLevel.Admin && !string.IsNullOrWhiteSpace(area))
        {
            using var areaCmd = conn.CreateCommand();
            areaCmd.CommandText = "SELECT 1 FROM user_control_areas WHERE username=@User AND (area=@Area OR area='*') LIMIT 1;";
            areaCmd.Parameters.AddWithValue("@User", user);
            areaCmd.Parameters.AddWithValue("@Area", area);
            if (await areaCmd.ExecuteScalarAsync(ct) is null) return $"Kullanıcının '{area}' kontrol alanına erişimi yok.";
        }
        return null;
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(ct);
        try
        {
            if (_schemaReady) return;
            using var conn = _db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS tag_control_policies (
                    tag_id TEXT PRIMARY KEY,
                    area TEXT NOT NULL DEFAULT '',
                    minimum_role TEXT NOT NULL DEFAULT 'operator',
                    allowed_users TEXT NOT NULL DEFAULT ''
                );
                CREATE TABLE IF NOT EXISTS user_control_areas (
                    username TEXT NOT NULL,
                    area TEXT NOT NULL,
                    PRIMARY KEY(username, area)
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            _schemaReady = true;
        }
        finally { _schemaGate.Release(); }
    }
}
