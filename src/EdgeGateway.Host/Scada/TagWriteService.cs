using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;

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
    public DateTimeOffset Timestamp { get; set; }
}

public sealed class TagWriteResult
{
    public bool Success { get; set; }
    public string TagId { get; set; } = string.Empty;
    public double? OldValue { get; set; }
    public double NewValue { get; set; }
    public string? Error { get; set; }
    public long AuditLogId { get; set; }
}

/// <summary>
/// Supervisory-control service. A durable CommandIntent audit record is mandatory
/// before any physical write is attempted. If auditing is unavailable the command
/// fails closed and never reaches the PLC/device.
/// </summary>
public sealed class TagWriteService
{
    private readonly ITagRepository _tags;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly ISqliteConnectionFactory _db;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<TagWriteService> _logger;

    public TagWriteService(ITagRepository tags, ProtocolAdapterRegistry registry,
        ISqliteConnectionFactory db, IHubContext<EdgeHub> hub, ILogger<TagWriteService> logger)
    {
        _tags = tags; _registry = registry; _db = db; _hub = hub; _logger = logger;
    }

    public async Task<TagWriteResult> WriteAsync(long tagRowId, double value, string? userId, CancellationToken ct = default)
    {
        var user = string.IsNullOrWhiteSpace(userId) ? "operator" : userId;
        var tag = await _tags.GetByIdAsync(tagRowId, ct);
        if (tag is null) return new TagWriteResult { Success = false, Error = "Etiket bulunamadı." };

        if (tag.IsCalculated)
        {
            var msg = "Hesaplanan etikete yazılamaz (değeri formülden türetilir).";
            var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Rejected", msg, ct);
            return new TagWriteResult { Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id };
        }
        if (!tag.Writable)
        {
            var msg = "Etiket salt okunur (AccessLevel). Kontrol komutu reddedildi.";
            var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Rejected", msg, ct);
            return new TagWriteResult { Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id };
        }
        if (string.IsNullOrWhiteSpace(tag.AdapterInstance))
        {
            var msg = "Kontrol etiketi açık bir AdapterInstance belirtmelidir; protokol tipi fallback'i güvenli değildir.";
            var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Rejected", msg, ct);
            return new TagWriteResult { Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id };
        }

        var entry = _registry.Get(tag.AdapterInstance);
        if (entry is null)
        {
            var msg = $"Yapılandırılmış adaptör bulunamadı: '{tag.AdapterInstance}'.";
            var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Rejected", msg, ct);
            return new TagWriteResult { Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id };
        }

        // P0 invariant: no physical side effect without a durable intent record.
        var intentId = await LogAsync(tag.TagId, tag.Address, null, value, user, "CommandIntent", null, ct);

        bool success;
        double? oldValue;
        string? error;
        switch (entry.Adapter)
        {
            case OpcUaAdapter opcUa:
                var opc = await opcUa.WriteNodeAsync(tag.Address, value, ct);
                success = opc.Success; oldValue = opc.OldValue; error = opc.Error; break;
            case ModbusTcpAdapter modbus:
                var mb = await modbus.WriteRegisterAsync(tag.Address, value, ct);
                success = mb.Success; oldValue = mb.OldValue; error = mb.Error; break;
            default:
                success = false; oldValue = null; error = $"Yazma bu adaptörde desteklenmiyor: {entry.Adapter.AdapterType}."; break;
        }

        long resultId;
        try
        {
            resultId = await LogAsync(tag.TagId, tag.Address, oldValue, value, user,
                success ? "CommandSucceeded" : "CommandFailed", error, ct);
        }
        catch (Exception ex)
        {
            // The device may already have changed state. Never report ordinary success.
            _logger.LogCritical(ex, "CONTROL STATE INDETERMINATE after intent #{IntentId}: {TagId}={Value}", intentId, tag.TagId, value);
            throw new InvalidOperationException(
                $"Control command outcome is indeterminate because result audit persistence failed (intent #{intentId}).", ex);
        }

        if (!success)
            return new TagWriteResult { Success = false, TagId = tag.TagId, OldValue = oldValue, NewValue = value, Error = error, AuditLogId = resultId };

        try
        {
            await _hub.Clients.All.SendAsync("TagWriteCompleted", new TagWriteNotification
            {
                TagId = tag.TagId, NewValue = value, OldValue = oldValue, UserId = user, Timestamp = DateTimeOffset.UtcNow,
            }, ct);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Yazma bildirimi yayınlanamadı."); }

        return new TagWriteResult { Success = true, TagId = tag.TagId, OldValue = oldValue, NewValue = value, AuditLogId = resultId };
    }

    private async Task<long> LogAsync(string tagId, string nodeId, double? oldValue, double newValue,
        string userId, string status, string? error, CancellationToken ct)
    {
        try
        {
            using var conn = _db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO tag_write_logs
                    (tag_id, node_id, old_value, new_value, user_id, status, error_message, timestamp)
                VALUES (@TagId, @NodeId, @OldValue, @NewValue, @UserId, @Status, @Error, @Timestamp);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("@TagId", tagId);
            cmd.Parameters.AddWithValue("@NodeId", nodeId ?? string.Empty);
            cmd.Parameters.AddWithValue("@OldValue", (object?)oldValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@NewValue", newValue);
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@Status", status);
            cmd.Parameters.AddWithValue("@Error", (object?)error ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Timestamp", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "CONTROL AUDIT PERSISTENCE FAILED: {TagId}={Value} ({Status}). Command must fail closed.", tagId, newValue, status);
            throw new InvalidOperationException("Control audit persistence failed; command cannot proceed safely.", ex);
        }
    }

    public async Task<List<TagWriteLog>> GetAuditLogAsync(string? tagId = null, int limit = 200, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection(); conn.Open(); using var cmd = conn.CreateCommand();
        var where = string.IsNullOrWhiteSpace(tagId) ? "" : "WHERE tag_id = @TagId";
        cmd.CommandText = $"""
            SELECT id, tag_id, node_id, old_value, new_value, user_id, status, error_message, timestamp
            FROM tag_write_logs {where} ORDER BY id DESC LIMIT {Math.Clamp(limit, 1, 2000)}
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
                Timestamp = DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            });
        }
        return logs;
    }
}

public sealed class TagWriteNotification
{
    public string TagId { get; set; } = string.Empty;
    public double NewValue { get; set; }
    public double? OldValue { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
}
