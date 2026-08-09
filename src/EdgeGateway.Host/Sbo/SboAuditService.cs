using System.Globalization;
using Dapper;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Sbo;

/// <summary>
/// ISA-101 Select-Before-Operate (SBO) iki aşamalı kontrol denetim servisi.
/// Kritik endüstriyel komutlar için tam yaşam döngüsü yönetimi:
/// Pending → Approved (onaylandı, yürütülebilir) → Executed → Cancelled / Expired.
/// Tüm adımlar sbo_audit_log tablosunda denetim izi olarak saklanır.
/// </summary>
public sealed class SboAuditService
{
    private const int DefaultTimeoutSeconds = 30;

    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SboAuditService> _logger;

    public SboAuditService(ISqliteConnectionFactory connectionFactory, ILogger<SboAuditService> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    /// <summary>
    /// Seçme aşaması: operatör bir etiket ve hedef değer seçer.
    /// Bu, sbo_audit_log'a "Pending" durumunda bir kayıt oluşturur.
    /// Dönen SboSession ile onaylama/iptal etme/çalıştırma yapılır.
    /// </summary>
    public async Task<SboSession> SelectAsync(
        string tagId,
        double targetValue,
        string userId,
        string userName,
        string sessionId,
        int timeoutSeconds = DefaultTimeoutSeconds,
        CancellationToken ct = default)
    {
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.AddSeconds(timeoutSeconds);

        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(
            """
            INSERT INTO sbo_audit_log (id, tag_id, user_id, user_name, session_id, target_value, state, created_at, expires_at, signature)
            VALUES (@id, @tagId, @userId, @userName, @sessionId, @targetValue, 'Pending', @createdAt, @expiresAt, '');
            """,
            new
            {
                id,
                tagId,
                userId,
                userName,
                sessionId,
                targetValue,
                createdAt = now.ToString("O", CultureInfo.InvariantCulture),
                expiresAt = expiresAt.ToString("O", CultureInfo.InvariantCulture),
            });

        _logger.LogInformation("SBO Select: {TagId} → {Value} by {User} (session {Session}, expires {Expires})",
            tagId, targetValue, userId, sessionId, expiresAt);

        return new SboSession
        {
            Id = id,
            TagId = tagId,
            TargetValue = targetValue,
            UserId = userId,
            UserName = userName,
            SessionId = sessionId,
            ExpiresAt = expiresAt,
            State = "Pending",
        };
    }

    /// <summary>
    /// Onaylama aşaması: denetçi/amir SBO oturumunu onaylar.
    /// Durum "Approved" olarak güncellenir, ardından yürütülebilir.
    /// </summary>
    public async Task<bool> ConfirmAsync(string sboId, string confirmedBy, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        var affected = await connection.ExecuteAsync(
            """
            UPDATE sbo_audit_log
            SET state = 'Approved', confirmed_at = @confirmedAt, executed_by = @confirmedBy
            WHERE id = @id AND state = 'Pending' AND expires_at > @now;
            """,
            new
            {
                id = sboId,
                confirmedAt = now.ToString("O", CultureInfo.InvariantCulture),
                confirmedBy,
                now = now.ToString("O", CultureInfo.InvariantCulture),
            });

        if (affected > 0)
        {
            _logger.LogInformation("SBO Confirm: {Id} approved by {By}", sboId, confirmedBy);
            return true;
        }

        _logger.LogWarning("SBO Confirm failed: {Id} not found, not pending, or expired", sboId);
        return false;
    }

    /// <summary>
    /// Yürütme aşaması: onaylanmış bir SBO komutunu gerçekleştirir.
    /// Durum "Executed" olarak güncellenir ve tag_write_logs'a da kayıt düşülür (dışarıdan).
    /// </summary>
    public async Task<bool> ExecuteAsync(string sboId, string executedBy, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        var affected = await connection.ExecuteAsync(
            """
            UPDATE sbo_audit_log
            SET state = 'Executed', executed_at = @executedAt, executed_by = @executedBy
            WHERE id = @id AND state = 'Approved' AND expires_at > @now;
            """,
            new
            {
                id = sboId,
                executedAt = now.ToString("O", CultureInfo.InvariantCulture),
                executedBy,
                now = now.ToString("O", CultureInfo.InvariantCulture),
            });

        if (affected > 0)
        {
            _logger.LogInformation("SBO Execute: {Id} executed by {By}", sboId, executedBy);
            return true;
        }

        _logger.LogWarning("SBO Execute failed: {Id} not found, not approved, or expired", sboId);
        return false;
    }

    /// <summary>
    /// İptal: Bekleyen veya onaylanmış bir SBO oturumunu iptal eder.
    /// </summary>
    public async Task<bool> CancelAsync(string sboId, string cancelledBy, string? reason = null, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        var affected = await connection.ExecuteAsync(
            """
            UPDATE sbo_audit_log
            SET state = 'Cancelled', cancelled_at = @cancelledAt, cancelled_by = @cancelledBy, failure_reason = @reason
            WHERE id = @id AND state IN ('Pending', 'Approved');
            """,
            new
            {
                id = sboId,
                cancelledAt = now.ToString("O", CultureInfo.InvariantCulture),
                cancelledBy,
                reason = reason ?? string.Empty,
            });

        if (affected > 0)
        {
            _logger.LogInformation("SBO Cancel: {Id} cancelled by {By} (reason: {Reason})", sboId, cancelledBy, reason);
            return true;
        }

        _logger.LogWarning("SBO Cancel failed: {Id} not found or not in cancellable state", sboId);
        return false;
    }

    /// <summary>
    /// Süresi dolmuş tüm "Pending" SBO oturumlarını "Expired" olarak işaretler.
    /// Arka plan servisi tarafından periyodik olarak çağrılır.
    /// </summary>
    public async Task<int> ExpireStaleAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        var affected = await connection.ExecuteAsync(
            """
            UPDATE sbo_audit_log
            SET state = 'Expired', failure_reason = 'SBO timeout expired'
            WHERE state = 'Pending' AND expires_at <= @now;
            """,
            new { now = now.ToString("O", CultureInfo.InvariantCulture) });

        if (affected > 0)
        {
            _logger.LogInformation("SBO Expire: {Count} stale pending sessions expired", affected);
        }

        return affected;
    }

    /// <summary>
    /// Belirli bir kullanıcı oturumundaki aktif (Pending/Approved) SBO kayıtlarını döner.
    /// </summary>
    public async Task<IReadOnlyList<SboRecord>> GetActiveBySessionAsync(string sessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var connection = _connectionFactory.CreateConnection();
        var rows = await connection.QueryAsync<SboRecord>(
            """
            SELECT id, tag_id, user_id, user_name, session_id, target_value, state,
                   created_at, confirmed_at, executed_at, cancelled_at, expires_at,
                   executed_by, cancelled_by, failure_reason
            FROM sbo_audit_log
            WHERE session_id = @sessionId AND state IN ('Pending', 'Approved') AND expires_at > @now
            ORDER BY created_at DESC;
            """,
            new { sessionId, now = now.ToString("O", CultureInfo.InvariantCulture) });

        return rows.ToList();
    }

    /// <summary>
    /// Son N SBO denetim kaydını döner (tüm durumlar).
    /// </summary>
    public async Task<IReadOnlyList<SboRecord>> GetRecentAsync(int limit = 100, CancellationToken ct = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        var rows = await connection.QueryAsync<SboRecord>(
            """
            SELECT id, tag_id, user_id, user_name, session_id, target_value, state,
                   created_at, confirmed_at, executed_at, cancelled_at, expires_at,
                   executed_by, cancelled_by, failure_reason
            FROM sbo_audit_log
            ORDER BY created_at DESC
            LIMIT @limit;
            """,
            new { limit });

        return rows.ToList();
    }
}

/// <summary>
/// Aktif SBO oturumunun hafif temsili (API yanıtı için).
/// </summary>
public sealed class SboSession
{
    public string Id { get; set; } = string.Empty;
    public string TagId { get; set; } = string.Empty;
    public double TargetValue { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public string State { get; set; } = "Pending";
}

/// <summary>
/// sbo_audit_log tablosundan okunan tam denetim kaydı.
/// </summary>
public sealed class SboRecord
{
    public string Id { get; set; } = string.Empty;
    public string TagId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public double TargetValue { get; set; }
    public string State { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = string.Empty;
    public string? ConfirmedAt { get; set; }
    public string? ExecutedAt { get; set; }
    public string? CancelledAt { get; set; }
    public string ExpiresAt { get; set; } = string.Empty;
    public string? ExecutedBy { get; set; }
    public string? CancelledBy { get; set; }
    public string? FailureReason { get; set; }
}