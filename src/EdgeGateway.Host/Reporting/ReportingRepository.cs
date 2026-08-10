using System.Globalization;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Reporting;

/// <summary>
/// Module-owned SQLite persistence. Schema initialization is idempotent and every
/// public operation ensures it has completed, so endpoints do not race host startup.
/// </summary>
public sealed class ReportingRepository
{
    private const string ScheduleColumns =
        "id, name, report_type, formats, window_hours, recipients, cron_expression, " +
        "time_zone_id, enabled, next_run_at_utc, last_run_at_utc, created_at_utc, " +
        "updated_at_utc, claim_token";

    private const string LogColumns =
        "id, schedule_id, report_type, formats, window_hours, recipients, status, " +
        "started_at_utc, completed_at_utc, duration_ms, pdf_path, excel_path, " +
        "email_success, email_message, error_message";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS report_schedules (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            report_type TEXT NOT NULL,
            formats TEXT NOT NULL,
            window_hours REAL NOT NULL,
            recipients TEXT NOT NULL DEFAULT '',
            cron_expression TEXT NOT NULL,
            time_zone_id TEXT NOT NULL,
            enabled INTEGER NOT NULL DEFAULT 1,
            next_run_at_utc TEXT NULL,
            last_run_at_utc TEXT NULL,
            created_at_utc TEXT NOT NULL,
            updated_at_utc TEXT NOT NULL,
            claim_token TEXT NULL,
            claimed_until_utc TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_report_schedules_due
            ON report_schedules (enabled, next_run_at_utc, claimed_until_utc);

        CREATE TABLE IF NOT EXISTS report_generation_logs (
            id TEXT PRIMARY KEY,
            schedule_id TEXT NULL,
            report_type TEXT NOT NULL,
            formats TEXT NOT NULL,
            window_hours REAL NOT NULL,
            recipients TEXT NOT NULL DEFAULT '',
            status TEXT NOT NULL,
            started_at_utc TEXT NOT NULL,
            completed_at_utc TEXT NULL,
            duration_ms INTEGER NOT NULL DEFAULT 0,
            pdf_path TEXT NULL,
            excel_path TEXT NULL,
            email_success INTEGER NULL,
            email_message TEXT NULL,
            error_message TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_report_generation_logs_started
            ON report_generation_logs (started_at_utc DESC);

        CREATE INDEX IF NOT EXISTS IX_report_generation_logs_schedule
            ON report_generation_logs (schedule_id, started_at_utc DESC);
        """;

    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger<ReportingRepository> _logger;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private volatile bool _initialized;

    public ReportingRepository(
        ISqliteConnectionFactory db,
        ILogger<ReportingRepository> logger)
    {
        _db = db;
        _logger = logger;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default) =>
        EnsureSchemaAsync(force: false, cancellationToken);

    /// <summary>
    /// Reconciles module-owned tables after an HA database restore. A replica can
    /// come from an older application version and the normal startup initialization
    /// may already be cached, so this path deliberately executes the idempotent
    /// schema script again.
    /// </summary>
    public Task ReconcileSchemaAfterRestoreAsync(CancellationToken cancellationToken = default) =>
        EnsureSchemaAsync(force: true, cancellationToken);

    private async Task EnsureSchemaAsync(bool force, CancellationToken cancellationToken)
    {
        if (_initialized && !force) return;

        await _initializeLock.WaitAsync(cancellationToken);
        try
        {
            if (_initialized && !force) return;

            using var connection = _db.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = Schema;
            await command.ExecuteNonQueryAsync(cancellationToken);
            _initialized = true;
            _logger.LogInformation(
                force
                    ? "Reporting SQLite schema reconciled after database restore."
                    : "Reporting SQLite schema initialized.");
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    public async Task<List<ReportScheduleRecord>> ListSchedulesAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {ScheduleColumns} FROM report_schedules ORDER BY name, id";

        var result = new List<ReportScheduleRecord>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(MapSchedule(reader));
        }

        return result;
    }

    public async Task<ReportScheduleRecord?> GetScheduleAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        return await GetScheduleCoreAsync(id, claimToken: null, cancellationToken);
    }

    public async Task<ReportScheduleRecord> CreateScheduleAsync(
        ReportDefinition definition,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;

        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO report_schedules
                (id, name, report_type, formats, window_hours, recipients,
                 cron_expression, time_zone_id, enabled, next_run_at_utc,
                 last_run_at_utc, created_at_utc, updated_at_utc, claim_token,
                 claimed_until_utc)
            VALUES
                (@id, @name, @reportType, @formats, @windowHours, @recipients,
                 @cron, @timeZone, @enabled, @nextRun, NULL, @created, @updated,
                 NULL, NULL)
            """;
        BindDefinition(command, definition);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@created", ReportingValueCodec.ToIso(now));
        command.Parameters.AddWithValue("@updated", ReportingValueCodec.ToIso(now));
        await command.ExecuteNonQueryAsync(cancellationToken);

        return (await GetScheduleCoreAsync(id, claimToken: null, cancellationToken))!;
    }

    public async Task<ReportScheduleRecord?> UpdateScheduleAsync(
        string id,
        ReportDefinition definition,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE report_schedules SET
                name = @name,
                report_type = @reportType,
                formats = @formats,
                window_hours = @windowHours,
                recipients = @recipients,
                cron_expression = @cron,
                time_zone_id = @timeZone,
                enabled = @enabled,
                next_run_at_utc = @nextRun,
                updated_at_utc = @updated,
                claim_token = NULL,
                claimed_until_utc = NULL
            WHERE id = @id
            """;
        BindDefinition(command, definition);
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@updated", ReportingValueCodec.ToIso(DateTimeOffset.UtcNow));
        var affected = await command.ExecuteNonQueryAsync(cancellationToken);
        return affected == 0
            ? null
            : await GetScheduleCoreAsync(id, claimToken: null, cancellationToken);
    }

    public async Task<bool> DeleteScheduleAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM report_schedules WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        return await command.ExecuteNonQueryAsync(cancellationToken) > 0;
    }

    /// <summary>
    /// Claims one due schedule with a compare-and-swap UPDATE. The due timestamp is
    /// deliberately left unchanged until completion: if a process crashes, the lease
    /// expires and another active node safely retries the missed run.
    /// </summary>
    public async Task<ReportScheduleRecord?> TryClaimDueScheduleAsync(
        DateTimeOffset nowUtc,
        TimeSpan lease,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        var now = ReportingValueCodec.ToIso(nowUtc);

        for (var attempt = 0; attempt < 8; attempt++)
        {
            string? candidateId;
            using (var connection = _db.CreateConnection())
            using (var select = connection.CreateCommand())
            {
                select.CommandText = """
                    SELECT id FROM report_schedules
                    WHERE enabled = 1
                      AND next_run_at_utc IS NOT NULL
                      AND next_run_at_utc <= @now
                      AND (claim_token IS NULL OR claimed_until_utc IS NULL OR claimed_until_utc <= @now)
                    ORDER BY next_run_at_utc, id
                    LIMIT 1
                    """;
                select.Parameters.AddWithValue("@now", now);
                candidateId = Convert.ToString(
                    await select.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);
            }

            if (string.IsNullOrWhiteSpace(candidateId)) return null;

            var token = Guid.NewGuid().ToString("N");
            using (var connection = _db.CreateConnection())
            using (var claim = connection.CreateCommand())
            {
                claim.CommandText = """
                    UPDATE report_schedules SET
                        claim_token = @token,
                        claimed_until_utc = @claimedUntil
                    WHERE id = @id
                      AND enabled = 1
                      AND next_run_at_utc IS NOT NULL
                      AND next_run_at_utc <= @now
                      AND (claim_token IS NULL OR claimed_until_utc IS NULL OR claimed_until_utc <= @now)
                    """;
                claim.Parameters.AddWithValue("@token", token);
                claim.Parameters.AddWithValue("@claimedUntil", ReportingValueCodec.ToIso(nowUtc.Add(lease)));
                claim.Parameters.AddWithValue("@id", candidateId);
                claim.Parameters.AddWithValue("@now", now);

                if (await claim.ExecuteNonQueryAsync(cancellationToken) == 0)
                {
                    continue;
                }
            }

            return await GetScheduleCoreAsync(candidateId, token, cancellationToken);
        }

        return null;
    }

    public async Task ReleaseClaimAsync(
        string scheduleId,
        string claimToken,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE report_schedules SET claim_token = NULL, claimed_until_utc = NULL
            WHERE id = @id AND claim_token = @token
            """;
        command.Parameters.AddWithValue("@id", scheduleId);
        command.Parameters.AddWithValue("@token", claimToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsClaimOwnedAsync(
        string scheduleId,
        string claimToken,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM report_schedules
            WHERE id = @id AND enabled = 1 AND claim_token = @token
            """;
        command.Parameters.AddWithValue("@id", scheduleId);
        command.Parameters.AddWithValue("@token", claimToken);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 1;
    }

    public async Task<bool> RenewClaimAsync(
        string scheduleId,
        string claimToken,
        DateTimeOffset claimedUntilUtc,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE report_schedules SET claimed_until_utc = @claimedUntil
            WHERE id = @id AND enabled = 1 AND claim_token = @token
            """;
        command.Parameters.AddWithValue("@claimedUntil", ReportingValueCodec.ToIso(claimedUntilUtc));
        command.Parameters.AddWithValue("@id", scheduleId);
        command.Parameters.AddWithValue("@token", claimToken);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task CompleteClaimAsync(
        string scheduleId,
        string claimToken,
        DateTimeOffset completedAtUtc,
        DateTimeOffset? nextRunAtUtc,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE report_schedules SET
                last_run_at_utc = @completed,
                next_run_at_utc = @nextRun,
                enabled = CASE WHEN @nextRun IS NULL THEN 0 ELSE enabled END,
                claim_token = NULL,
                claimed_until_utc = NULL
            WHERE id = @id AND claim_token = @token
            """;
        command.Parameters.AddWithValue("@completed", ReportingValueCodec.ToIso(completedAtUtc));
        command.Parameters.AddWithValue("@nextRun", DbValue(ReportingValueCodec.ToIso(nextRunAtUtc)));
        command.Parameters.AddWithValue("@id", scheduleId);
        command.Parameters.AddWithValue("@token", claimToken);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ReportLogRecord> BeginLogAsync(
        ReportGenerationCommand generation,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        var record = new ReportLogRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            ScheduleId = generation.ScheduleId,
            ReportType = generation.ReportType,
            Formats = new List<string>(generation.Formats),
            WindowHours = generation.WindowHours,
            Recipients = new List<string>(generation.Recipients),
            Status = ReportRunStatuses.Running,
            StartedAtUtc = startedAtUtc,
        };

        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO report_generation_logs
                (id, schedule_id, report_type, formats, window_hours, recipients,
                 status, started_at_utc, completed_at_utc, duration_ms, pdf_path,
                 excel_path, email_success, email_message, error_message)
            VALUES
                (@id, @scheduleId, @reportType, @formats, @windowHours, @recipients,
                 @status, @started, NULL, 0, NULL, NULL, NULL, NULL, NULL)
            """;
        command.Parameters.AddWithValue("@id", record.Id);
        command.Parameters.AddWithValue("@scheduleId", DbValue(record.ScheduleId));
        command.Parameters.AddWithValue("@reportType", record.ReportType);
        command.Parameters.AddWithValue("@formats", ReportingValueCodec.EncodeFormats(record.Formats));
        command.Parameters.AddWithValue("@windowHours", record.WindowHours);
        command.Parameters.AddWithValue("@recipients", ReportingValueCodec.EncodeRecipients(record.Recipients));
        command.Parameters.AddWithValue("@status", record.Status);
        command.Parameters.AddWithValue("@started", ReportingValueCodec.ToIso(record.StartedAtUtc));
        await command.ExecuteNonQueryAsync(cancellationToken);
        return record;
    }

    public async Task CompleteLogAsync(
        string id,
        string status,
        DateTimeOffset completedAtUtc,
        long durationMs,
        string? pdfPath,
        string? excelPath,
        bool? emailSuccess,
        string? emailMessage,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE report_generation_logs SET
                status = @status,
                completed_at_utc = @completed,
                duration_ms = @duration,
                pdf_path = @pdfPath,
                excel_path = @excelPath,
                email_success = @emailSuccess,
                email_message = @emailMessage,
                error_message = @errorMessage
            WHERE id = @id
            """;
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@completed", ReportingValueCodec.ToIso(completedAtUtc));
        command.Parameters.AddWithValue("@duration", durationMs);
        command.Parameters.AddWithValue("@pdfPath", DbValue(pdfPath));
        command.Parameters.AddWithValue("@excelPath", DbValue(excelPath));
        command.Parameters.AddWithValue("@emailSuccess", emailSuccess.HasValue ? (emailSuccess.Value ? 1 : 0) : DBNull.Value);
        command.Parameters.AddWithValue("@emailMessage", DbValue(emailMessage));
        command.Parameters.AddWithValue("@errorMessage", DbValue(errorMessage));
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<ReportLogRecord>> ListLogsAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {LogColumns} FROM report_generation_logs ORDER BY started_at_utc DESC LIMIT @limit";
        command.Parameters.AddWithValue("@limit", limit);

        var result = new List<ReportLogRecord>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(MapLog(reader));
        }

        return result;
    }

    public async Task<ReportLogRecord?> GetLogAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {LogColumns} FROM report_generation_logs WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapLog(reader) : null;
    }

    private async Task<ReportScheduleRecord?> GetScheduleCoreAsync(
        string id,
        string? claimToken,
        CancellationToken cancellationToken)
    {
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = claimToken is null
            ? $"SELECT {ScheduleColumns} FROM report_schedules WHERE id = @id"
            : $"SELECT {ScheduleColumns} FROM report_schedules WHERE id = @id AND claim_token = @token";
        command.Parameters.AddWithValue("@id", id);
        if (claimToken is not null) command.Parameters.AddWithValue("@token", claimToken);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapSchedule(reader) : null;
    }

    private static void BindDefinition(SqliteCommand command, ReportDefinition definition)
    {
        command.Parameters.AddWithValue("@name", definition.Name);
        command.Parameters.AddWithValue("@reportType", definition.ReportType);
        command.Parameters.AddWithValue("@formats", ReportingValueCodec.EncodeFormats(definition.Formats));
        command.Parameters.AddWithValue("@windowHours", definition.WindowHours);
        command.Parameters.AddWithValue("@recipients", ReportingValueCodec.EncodeRecipients(definition.Recipients));
        command.Parameters.AddWithValue("@cron", definition.CronExpression ?? string.Empty);
        command.Parameters.AddWithValue("@timeZone", definition.TimeZoneId ?? "UTC");
        command.Parameters.AddWithValue("@enabled", definition.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("@nextRun", DbValue(ReportingValueCodec.ToIso(definition.NextRunAtUtc)));
    }

    private static ReportScheduleRecord MapSchedule(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        ReportType = reader.GetString(2),
        Formats = ReportingValueCodec.DecodeFormats(reader.GetString(3)),
        WindowHours = reader.GetDouble(4),
        Recipients = ReportingValueCodec.DecodeRecipients(reader.GetString(5)),
        CronExpression = reader.GetString(6),
        TimeZoneId = reader.GetString(7),
        Enabled = reader.GetInt64(8) != 0,
        NextRunAtUtc = reader.IsDBNull(9) ? null : ReportingValueCodec.ParseIso(reader.GetString(9)),
        LastRunAtUtc = reader.IsDBNull(10) ? null : ReportingValueCodec.ParseIso(reader.GetString(10)),
        CreatedAtUtc = ReportingValueCodec.ParseIso(reader.GetString(11)),
        UpdatedAtUtc = ReportingValueCodec.ParseIso(reader.GetString(12)),
        ClaimToken = reader.IsDBNull(13) ? null : reader.GetString(13),
    };

    private static ReportLogRecord MapLog(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        ScheduleId = reader.IsDBNull(1) ? null : reader.GetString(1),
        ReportType = reader.GetString(2),
        Formats = ReportingValueCodec.DecodeFormats(reader.GetString(3)),
        WindowHours = reader.GetDouble(4),
        Recipients = ReportingValueCodec.DecodeRecipients(reader.GetString(5)),
        Status = reader.GetString(6),
        StartedAtUtc = ReportingValueCodec.ParseIso(reader.GetString(7)),
        CompletedAtUtc = reader.IsDBNull(8) ? null : ReportingValueCodec.ParseIso(reader.GetString(8)),
        DurationMs = reader.GetInt64(9),
        PdfPath = reader.IsDBNull(10) ? null : reader.GetString(10),
        ExcelPath = reader.IsDBNull(11) ? null : reader.GetString(11),
        EmailSuccess = reader.IsDBNull(12) ? null : reader.GetInt64(12) != 0,
        EmailMessage = reader.IsDBNull(13) ? null : reader.GetString(13),
        ErrorMessage = reader.IsDBNull(14) ? null : reader.GetString(14),
    };

    private static object DbValue(string? value) => (object?)value ?? DBNull.Value;
}
