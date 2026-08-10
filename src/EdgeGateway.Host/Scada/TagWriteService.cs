using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Scada;

/// <summary>Bir yazma denemesinin denetim kaydı.</summary>
public sealed class TagWriteLog
{
    public long Id { get; set; }
    public string TagId { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public double? OldValue { get; set; }
    public double NewValue { get; set; }
    public string UserId { get; set; } = "operator";

    /// <summary>"Success" | "Failed"</summary>
    public string Status { get; set; } = "Success";

    public string? ErrorMessage { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}

/// <summary>Yazma isteğinin sonucu (API yanıtı).</summary>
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
/// Etiket yazma (supervisory control) servisi.
///
/// ENDÜSTRİYEL GÜVENLİK: Bu servis üç şeyi garanti eder —
///   1. Yalnızca <see cref="TagDefinition.Writable"/> olan etiketlere yazılır.
///   2. Hesaplanan etiketlere ASLA yazılamaz (türetilmiş değerdir).
///   3. Başarılı/başarısız HER deneme <c>tag_write_logs</c> tablosuna işlenir.
///
/// Select-Before-Operate onayı istemci tarafında zorunlu kılınır; sunucu tarafı
/// ise yetkisiz/uygunsuz yazmayı burada reddeder.
/// </summary>
public sealed class TagWriteService
{
    private readonly ITagRepository _tags;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly ISqliteConnectionFactory _db;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<TagWriteService> _logger;

    public TagWriteService(
        ITagRepository tags,
        ProtocolAdapterRegistry registry,
        ISqliteConnectionFactory db,
        IHubContext<EdgeHub> hub,
        ILogger<TagWriteService> logger)
    {
        _tags = tags;
        _registry = registry;
        _db = db;
        _hub = hub;
        _logger = logger;
    }

    /// <summary>
    /// Etikete değer yazar. Erişim denetimi yapar, OPC UA üzerinden yazar,
    /// denetim kaydı oluşturur ve sonucu SignalR ile yayınlar.
    /// </summary>
    public async Task<TagWriteResult> WriteAsync(
        long tagRowId,
        double value,
        string? userId,
        CancellationToken ct = default)
    {
        var user = string.IsNullOrWhiteSpace(userId) ? "operator" : userId;

        var tag = await _tags.GetByIdAsync(tagRowId, ct);
        if (tag is null)
        {
            return new TagWriteResult { Success = false, Error = "Etiket bulunamadı." };
        }

        // --- Erişim denetimi ---
        if (tag.IsCalculated)
        {
            var msg = "Hesaplanan etikete yazılamaz (değeri formülden türetilir).";
            await LogAsync(tag.TagId, tag.Address, null, value, user, "Failed", msg, ct);
            return new TagWriteResult { Success = false, TagId = tag.TagId, NewValue = value, Error = msg };
        }

        if (!tag.Writable)
        {
            var msg = "Etiket salt okunur (AccessLevel). Kontrol komutu reddedildi.";
            _logger.LogWarning(
                "Yazma REDDEDİLDİ: {TagId} salt okunur (kullanıcı {User}).", tag.TagId, user);
            var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Failed", msg, ct);
            return new TagWriteResult
            {
                Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id,
            };
        }

        // --- Adaptörü bul ---
        var entry = !string.IsNullOrWhiteSpace(tag.AdapterInstance)
            ? _registry.Get(tag.AdapterInstance)
            : _registry.GetByType(tag.Protocol);

        // --- Yaz (OPC UA veya Modbus TCP) ---
        bool writeSuccess;
        double? oldValue = null;
        string? writeError;

        switch (entry?.Adapter)
        {
            case OpcUaAdapter opcUa:
            {
                var r = await opcUa.WriteNodeAsync(tag.Address, value, ct);
                writeSuccess = r.Success; oldValue = r.OldValue; writeError = r.Error;
                break;
            }
            case ModbusTcpAdapter modbus:
            {
                var r = await modbus.WriteRegisterAsync(tag.Address, value, ct);
                writeSuccess = r.Success; oldValue = r.OldValue; writeError = r.Error;
                break;
            }
            default:
            {
                var msg = $"Yazma bu protokolde desteklenmiyor (etiket protokolü: '{tag.Protocol}'). " +
                          "OPC UA veya Modbus TCP adaptörü gerekir.";
                var id = await LogAsync(tag.TagId, tag.Address, null, value, user, "Failed", msg, ct);
                return new TagWriteResult
                {
                    Success = false, TagId = tag.TagId, NewValue = value, Error = msg, AuditLogId = id,
                };
            }
        }

        var logId = await LogAsync(
            tag.TagId, tag.Address, oldValue, value, user,
            writeSuccess ? "Success" : "Failed", writeError, ct);

        if (!writeSuccess)
        {
            return new TagWriteResult
            {
                Success = false,
                TagId = tag.TagId,
                OldValue = oldValue,
                NewValue = value,
                Error = writeError,
                AuditLogId = logId,
            };
        }

        _logger.LogInformation(
            "KONTROL: {User} → {TagId} = {Value} (önceki {Old}) [denetim #{LogId}]",
            user, tag.TagId, value, oldValue, logId);

        // Operatör istasyonlarına anında geri bildirim.
        try
        {
            await _hub.Clients.All.SendAsync("TagWriteCompleted", new TagWriteNotification
            {
                TagId = tag.TagId,
                NewValue = value,
                OldValue = oldValue,
                UserId = user,
                Timestamp = DateTimeOffset.UtcNow,
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Yazma bildirimi yayınlanamadı.");
        }

        return new TagWriteResult
        {
            Success = true,
            TagId = tag.TagId,
            OldValue = oldValue,
            NewValue = value,
            AuditLogId = logId,
        };
    }

    /// <summary>Denetim kaydını yazar ve satır kimliğini döndürür.</summary>
    private async Task<long> LogAsync(
        string tagId,
        string nodeId,
        double? oldValue,
        double newValue,
        string userId,
        string status,
        string? error,
        CancellationToken ct)
    {
        try
        {
            using var conn = _db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO tag_write_logs
                    (tag_id, node_id, old_value, new_value, user_id, status, error_message, timestamp)
                VALUES
                    (@TagId, @NodeId, @OldValue, @NewValue, @UserId, @Status, @Error, @Timestamp);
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
            // Denetim kaydı yazılamazsa bunu MUTLAKA bil — sessizce yutma.
            _logger.LogError(ex,
                "DENETİM KAYDI YAZILAMADI: {TagId} = {Value} ({Status}).", tagId, newValue, status);
            return 0;
        }
    }

    /// <summary>Denetim kayıtlarını döndürür (en yeni önce).</summary>
    public async Task<List<TagWriteLog>> GetAuditLogAsync(
        string? tagId = null,
        int limit = 200,
        CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();

        var where = string.IsNullOrWhiteSpace(tagId) ? "" : "WHERE tag_id = @TagId";
        cmd.CommandText = $"""
            SELECT id, tag_id, node_id, old_value, new_value, user_id, status, error_message, timestamp
            FROM tag_write_logs
            {where}
            ORDER BY id DESC
            LIMIT {Math.Clamp(limit, 1, 2000)}
            """;
        if (!string.IsNullOrWhiteSpace(tagId))
        {
            cmd.Parameters.AddWithValue("@TagId", tagId);
        }

        var logs = new List<TagWriteLog>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            logs.Add(new TagWriteLog
            {
                Id = reader.GetInt64(0),
                TagId = reader.GetString(1),
                NodeId = reader.GetString(2),
                OldValue = reader.IsDBNull(3) ? null : reader.GetDouble(3),
                NewValue = reader.GetDouble(4),
                UserId = reader.GetString(5),
                Status = reader.GetString(6),
                ErrorMessage = reader.IsDBNull(7) ? null : reader.GetString(7),
                Timestamp = DateTimeOffset.Parse(
                    reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            });
        }

        return logs;
    }
}

/// <summary>SignalR yazma tamamlandı bildirimi.</summary>
public sealed class TagWriteNotification
{
    public string TagId { get; set; } = string.Empty;
    public double NewValue { get; set; }
    public double? OldValue { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
}
