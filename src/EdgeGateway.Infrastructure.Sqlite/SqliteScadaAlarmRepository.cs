using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>alarm_rules</c> ve <c>alarm_events</c> tabloları üzerinde SCADA alarm
/// kalıcılığı. Ham ADO.NET kullanılır (AOT güvenli, TEXT zaman damgaları elle çözülür).
/// </summary>
public sealed class SqliteScadaAlarmRepository : IScadaAlarmRepository
{
    private const string RuleColumns =
        "id, tag_id, name, severity, alarm_type, threshold_value, deadband, " +
        "is_enabled, notify_email, suppress_until, suppress_reason, suppressed_by, created_at, updated_at, " +
        "auto_create_work_order, delay_on_seconds, delay_off_seconds";

    private const string EventColumns =
        "id, rule_id, tag_id, rule_name, severity, alarm_type, state, " +
        "value_at_trigger, threshold_value, triggered_at, cleared_at, " +
        "acknowledged_at, acknowledged_by, shelved_until, shelved_by, shelved_reason, " +
        "last_occurrence_time, occurrence_count";

    private readonly ISqliteConnectionFactory _db;

    public SqliteScadaAlarmRepository(ISqliteConnectionFactory db) => _db = db;

    // =============================== Kurallar ===============================

    /// <inheritdoc />
    public Task<List<ScadaAlarmRule>> GetRulesAsync(CancellationToken ct = default) =>
        QueryRulesAsync($"SELECT {RuleColumns} FROM alarm_rules ORDER BY tag_id, alarm_type", ct);

    /// <inheritdoc />
    public Task<List<ScadaAlarmRule>> GetEnabledRulesAsync(CancellationToken ct = default) =>
        QueryRulesAsync($"SELECT {RuleColumns} FROM alarm_rules WHERE is_enabled = 1", ct);

    private async Task<List<ScadaAlarmRule>> QueryRulesAsync(string sql, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;

        var rules = new List<ScadaAlarmRule>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rules.Add(MapRule(reader));
        }
        return rules;
    }

    /// <inheritdoc />
    public async Task<ScadaAlarmRule?> GetRuleByIdAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {RuleColumns} FROM alarm_rules WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapRule(reader) : null;
    }

    /// <inheritdoc />
    public async Task<ScadaAlarmRule> SaveRuleAsync(ScadaAlarmRule rule, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(rule.Id))
        {
            rule.Id = Guid.NewGuid().ToString("N");
            rule.CreatedAt = now;
        }
        else if (rule.CreatedAt == default)
        {
            rule.CreatedAt = now;
        }
        rule.UpdatedAt = now;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO alarm_rules
                (id, tag_id, name, severity, alarm_type, threshold_value, deadband,
                 is_enabled, notify_email, suppress_until, suppress_reason, suppressed_by,
                 created_at, updated_at, auto_create_work_order, delay_on_seconds, delay_off_seconds)
            VALUES
                (@Id, @TagId, @Name, @Severity, @AlarmType, @Threshold, @Deadband,
                 @IsEnabled, @NotifyEmail, NULL, NULL, NULL,
                 @CreatedAt, @UpdatedAt, @AutoCreateWorkOrder, @DelayOn, @DelayOff)
            ON CONFLICT(id) DO UPDATE SET
                tag_id = excluded.tag_id,
                name = excluded.name,
                severity = excluded.severity,
                alarm_type = excluded.alarm_type,
                threshold_value = excluded.threshold_value,
                deadband = excluded.deadband,
                is_enabled = excluded.is_enabled,
                notify_email = excluded.notify_email,
                auto_create_work_order = excluded.auto_create_work_order,
                delay_on_seconds = excluded.delay_on_seconds,
                delay_off_seconds = excluded.delay_off_seconds,
                updated_at = excluded.updated_at
            """;
        cmd.Parameters.AddWithValue("@Id", rule.Id);
        cmd.Parameters.AddWithValue("@TagId", rule.TagId);
        cmd.Parameters.AddWithValue("@Name", rule.Name);
        cmd.Parameters.AddWithValue("@Severity", rule.Severity);
        cmd.Parameters.AddWithValue("@AlarmType", rule.AlarmType);
        cmd.Parameters.AddWithValue("@Threshold", rule.ThresholdValue);
        cmd.Parameters.AddWithValue("@Deadband", rule.Deadband);
        cmd.Parameters.AddWithValue("@IsEnabled", rule.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@NotifyEmail", rule.NotifyEmail ? 1 : 0);
        cmd.Parameters.AddWithValue("@AutoCreateWorkOrder", rule.AutoCreateWorkOrder ? 1 : 0);
        cmd.Parameters.AddWithValue("@DelayOn", Math.Max(0, rule.DelayOnSeconds));
        cmd.Parameters.AddWithValue("@DelayOff", Math.Max(0, rule.DelayOffSeconds));
        cmd.Parameters.AddWithValue("@CreatedAt", Iso(rule.CreatedAt));
        cmd.Parameters.AddWithValue("@UpdatedAt", Iso(rule.UpdatedAt));

        await cmd.ExecuteNonQueryAsync(ct);
        // Suppression state and actor are server-controlled by the dedicated
        // suppress/unsuppress operations. Return the persisted row so a caller
        // cannot make a spoofed actor appear accepted in the response.
        return await GetRuleByIdAsync(rule.Id, ct) ?? rule;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRuleAsync(string id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM alarm_rules WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    // ================================ Olaylar ================================

    /// <inheritdoc />
    public async Task<ScadaAlarmEvent?> GetOpenEventAsync(string ruleId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {EventColumns} FROM alarm_events
            WHERE rule_id = @RuleId AND state IN ('ActiveUnack', 'ActiveAck')
            ORDER BY id DESC LIMIT 1
            """;
        cmd.Parameters.AddWithValue("@RuleId", ruleId);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapEvent(reader) : null;
    }

    /// <inheritdoc />
    public Task<List<ScadaAlarmEvent>> GetOpenLifecycleEventsAsync(CancellationToken ct = default) =>
        QueryEventsAsync($"""
            SELECT {EventColumns} FROM alarm_events
            WHERE state IN ('ActiveUnack', 'ActiveAck', 'ClearedUnack')
            ORDER BY triggered_at DESC
            """, ct);

    /// <inheritdoc />
    public async Task<long> InsertEventAsync(ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO alarm_events
                (rule_id, tag_id, rule_name, severity, alarm_type, state,
                 value_at_trigger, threshold_value, triggered_at, cleared_at,
                 acknowledged_at, acknowledged_by, last_occurrence_time, occurrence_count)
            VALUES
                (@RuleId, @TagId, @RuleName, @Severity, @AlarmType, @State,
                 @ValueAtTrigger, @ThresholdValue, @TriggeredAt, @ClearedAt,
                 @AcknowledgedAt, @AcknowledgedBy, @LastOccurrenceTime, @OccurrenceCount);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("@RuleId", evt.RuleId);
        cmd.Parameters.AddWithValue("@TagId", evt.TagId);
        cmd.Parameters.AddWithValue("@RuleName", evt.RuleName);
        cmd.Parameters.AddWithValue("@Severity", evt.Severity);
        cmd.Parameters.AddWithValue("@AlarmType", evt.AlarmType);
        cmd.Parameters.AddWithValue("@State", evt.State);
        cmd.Parameters.AddWithValue("@ValueAtTrigger", evt.ValueAtTrigger);
        cmd.Parameters.AddWithValue("@ThresholdValue", evt.ThresholdValue);
        cmd.Parameters.AddWithValue("@TriggeredAt", Iso(evt.TriggeredAt));
        cmd.Parameters.AddWithValue("@ClearedAt", (object?)IsoOrNull(evt.ClearedAt) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AcknowledgedAt", (object?)IsoOrNull(evt.AcknowledgedAt) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AcknowledgedBy", (object?)evt.AcknowledgedBy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@LastOccurrenceTime", Iso(evt.LastOccurrenceTime == default ? evt.TriggeredAt : evt.LastOccurrenceTime));
        cmd.Parameters.AddWithValue("@OccurrenceCount", evt.OccurrenceCount);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        evt.Id = id;
        return id;
    }

    /// <inheritdoc />
    public async Task InsertEventsBatchAsync(IReadOnlyList<ScadaAlarmEvent> events, CancellationToken ct = default)
    {
        if (events.Count == 0) return;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO alarm_events
                    (rule_id, tag_id, rule_name, severity, alarm_type, state,
                     value_at_trigger, threshold_value, triggered_at, cleared_at,
                     acknowledged_at, acknowledged_by, last_occurrence_time, occurrence_count)
                VALUES
                    (@RuleId, @TagId, @RuleName, @Severity, @AlarmType, @State,
                     @ValueAtTrigger, @ThresholdValue, @TriggeredAt, @ClearedAt,
                     @AcknowledgedAt, @AcknowledgedBy, @LastOccurrenceTime, @OccurrenceCount);
                SELECT last_insert_rowid();
                """;

            var pRuleId = cmd.Parameters.Add("@RuleId", SqliteType.Text);
            var pTagId = cmd.Parameters.Add("@TagId", SqliteType.Text);
            var pRuleName = cmd.Parameters.Add("@RuleName", SqliteType.Text);
            var pSeverity = cmd.Parameters.Add("@Severity", SqliteType.Text);
            var pAlarmType = cmd.Parameters.Add("@AlarmType", SqliteType.Text);
            var pState = cmd.Parameters.Add("@State", SqliteType.Text);
            var pValueAtTrigger = cmd.Parameters.Add("@ValueAtTrigger", SqliteType.Real);
            var pThresholdValue = cmd.Parameters.Add("@ThresholdValue", SqliteType.Real);
            var pTriggeredAt = cmd.Parameters.Add("@TriggeredAt", SqliteType.Text);
            var pClearedAt = cmd.Parameters.Add("@ClearedAt", SqliteType.Text);
            var pAcknowledgedAt = cmd.Parameters.Add("@AcknowledgedAt", SqliteType.Text);
            var pAcknowledgedBy = cmd.Parameters.Add("@AcknowledgedBy", SqliteType.Text);
            var pLastOccurrenceTime = cmd.Parameters.Add("@LastOccurrenceTime", SqliteType.Text);
            var pOccurrenceCount = cmd.Parameters.Add("@OccurrenceCount", SqliteType.Integer);

            foreach (var evt in events)
            {
                pRuleId.Value = evt.RuleId;
                pTagId.Value = evt.TagId;
                pRuleName.Value = evt.RuleName;
                pSeverity.Value = evt.Severity;
                pAlarmType.Value = evt.AlarmType;
                pState.Value = evt.State;
                pValueAtTrigger.Value = evt.ValueAtTrigger;
                pThresholdValue.Value = evt.ThresholdValue;
                pTriggeredAt.Value = Iso(evt.TriggeredAt);
                pClearedAt.Value = (object?)IsoOrNull(evt.ClearedAt) ?? DBNull.Value;
                pAcknowledgedAt.Value = (object?)IsoOrNull(evt.AcknowledgedAt) ?? DBNull.Value;
                pAcknowledgedBy.Value = (object?)evt.AcknowledgedBy ?? DBNull.Value;
                pLastOccurrenceTime.Value = Iso(evt.LastOccurrenceTime == default ? evt.TriggeredAt : evt.LastOccurrenceTime);
                pOccurrenceCount.Value = evt.OccurrenceCount;

                var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                evt.Id = id;
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<bool> UpdateEventStateAsync(ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET
                state = @State,
                cleared_at = @ClearedAt,
                acknowledged_at = @AcknowledgedAt,
                acknowledged_by = @AcknowledgedBy
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", evt.Id);
        cmd.Parameters.AddWithValue("@State", evt.State);
        cmd.Parameters.AddWithValue("@ClearedAt", (object?)IsoOrNull(evt.ClearedAt) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AcknowledgedAt", (object?)IsoOrNull(evt.AcknowledgedAt) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AcknowledgedBy", (object?)evt.AcknowledgedBy ?? DBNull.Value);

        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> UpdateOccurrenceAsync(long eventId, DateTimeOffset lastOccurrenceTime, int occurrenceCount, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET
                last_occurrence_time = @LastOccurrenceTime,
                occurrence_count = @OccurrenceCount
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", eventId);
        cmd.Parameters.AddWithValue("@LastOccurrenceTime", Iso(lastOccurrenceTime));
        cmd.Parameters.AddWithValue("@OccurrenceCount", occurrenceCount);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task BulkUpdateEventStatesAsync(IReadOnlyList<ScadaAlarmEvent> events, CancellationToken ct = default)
    {
        if (events.Count == 0) return;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE alarm_events SET
                    state = @State,
                    cleared_at = @ClearedAt,
                    acknowledged_at = @AcknowledgedAt,
                    acknowledged_by = @AcknowledgedBy
                WHERE id = @Id
                """;

            var pId = cmd.Parameters.Add("@Id", SqliteType.Integer);
            var pState = cmd.Parameters.Add("@State", SqliteType.Text);
            var pClearedAt = cmd.Parameters.Add("@ClearedAt", SqliteType.Text);
            var pAcknowledgedAt = cmd.Parameters.Add("@AcknowledgedAt", SqliteType.Text);
            var pAcknowledgedBy = cmd.Parameters.Add("@AcknowledgedBy", SqliteType.Text);

            foreach (var evt in events)
            {
                pId.Value = evt.Id;
                pState.Value = evt.State;
                pClearedAt.Value = (object?)IsoOrNull(evt.ClearedAt) ?? DBNull.Value;
                pAcknowledgedAt.Value = (object?)IsoOrNull(evt.AcknowledgedAt) ?? DBNull.Value;
                pAcknowledgedBy.Value = (object?)evt.AcknowledgedBy ?? DBNull.Value;

                await cmd.ExecuteNonQueryAsync(ct);
            }

            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    /// <inheritdoc />
    public Task<List<ScadaAlarmEvent>> GetActiveEventsAsync(CancellationToken ct = default) =>
        QueryEventsAsync($"""
            SELECT {EventColumns} FROM alarm_events
            WHERE state IN ('ActiveUnack', 'ActiveAck')
            ORDER BY
                CASE severity WHEN 'Critical' THEN 3 WHEN 'Warning' THEN 2 ELSE 1 END DESC,
                triggered_at DESC
            """, ct);

    /// <inheritdoc />
    public Task<List<ScadaAlarmEvent>> GetEventHistoryAsync(int limit = 200, CancellationToken ct = default) =>
        QueryEventsAsync($"""
            SELECT {EventColumns} FROM alarm_events
            ORDER BY triggered_at DESC
            LIMIT {Math.Clamp(limit, 1, 5000)}
            """, ct);

    private async Task<List<ScadaAlarmEvent>> QueryEventsAsync(string sql, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;

        var events = new List<ScadaAlarmEvent>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            events.Add(MapEvent(reader));
        }
        return events;
    }

    /// <inheritdoc />
    public async Task<ScadaAlarmEvent?> GetEventByIdAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM alarm_events WHERE id = @Id";
        cmd.Parameters.AddWithValue("@Id", id);

        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapEvent(reader) : null;
    }

    /// <inheritdoc />
    public async Task<ScadaAlarmEvent?> AcknowledgeAsync(long id, string? acknowledgedBy, CancellationToken ct = default)
    {
        var evt = await GetEventByIdAsync(id, ct);
        if (evt is null || !AlarmStates.IsUnacknowledged(evt.State))
        {
            return evt; // Yoksa veya zaten onaylıysa değişiklik yok.
        }

        evt.State = AlarmStates.IsActive(evt.State) ? AlarmStates.ActiveAck : AlarmStates.ClearedAck;
        evt.AcknowledgedAt = DateTimeOffset.UtcNow;
        evt.AcknowledgedBy = string.IsNullOrWhiteSpace(acknowledgedBy) ? "operator" : acknowledgedBy;

        await UpdateEventStateAsync(evt, ct);
        return evt;
    }

    /// <inheritdoc />
    public async Task<int> AcknowledgeAllAsync(string? acknowledgedBy, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET
                state = CASE state
                    WHEN 'ActiveUnack' THEN 'ActiveAck'
                    WHEN 'ClearedUnack' THEN 'ClearedAck'
                    ELSE state END,
                acknowledged_at = @At,
                acknowledged_by = @By
            WHERE state IN ('ActiveUnack', 'ClearedUnack')
            """;
        cmd.Parameters.AddWithValue("@At", Iso(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@By", string.IsNullOrWhiteSpace(acknowledgedBy) ? "operator" : acknowledgedBy);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <inheritdoc />
    public async Task<AlarmSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();

        var summary = new AlarmSummary();

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT severity, COUNT(*) FROM alarm_events
                WHERE state IN ('ActiveUnack', 'ActiveAck')
                GROUP BY severity
                """;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var count = reader.GetInt32(1);
                switch (reader.GetString(0))
                {
                    case AlarmSeverities.Critical: summary.CriticalActive = count; break;
                    case AlarmSeverities.Warning: summary.WarningActive = count; break;
                    default: summary.InfoActive = count; break;
                }
            }
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM alarm_events WHERE triggered_at >= @Since";
            cmd.Parameters.AddWithValue("@Since", Iso(DateTimeOffset.UtcNow.Date));
            summary.TotalToday = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM alarm_events WHERE state IN ('ActiveUnack', 'ClearedUnack')";
            summary.Unacknowledged = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        return summary;
    }

    // ---------------- yardımcılar ----------------

    private static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static string? IsoOrNull(DateTimeOffset? value) =>
        value.HasValue ? Iso(value.Value) : null;

    private static DateTimeOffset ParseTs(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static DateTimeOffset? ParseTsOrNull(SqliteDataReader r, int ordinal) =>
        r.IsDBNull(ordinal) ? null : ParseTs(r.GetString(ordinal));

    private static ScadaAlarmRule MapRule(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        TagId = r.GetString(1),
        Name = r.GetString(2),
        Severity = r.GetString(3),
        AlarmType = r.GetString(4),
        ThresholdValue = r.GetDouble(5),
        Deadband = r.GetDouble(6),
        IsEnabled = r.GetInt32(7) != 0,
        NotifyEmail = r.GetInt32(8) != 0,
        SuppressUntil = ParseTsOrNull(r, 9),
        SuppressReason = r.IsDBNull(10) ? null : r.GetString(10),
        SuppressedBy = r.IsDBNull(11) ? null : r.GetString(11),
        CreatedAt = ParseTs(r.GetString(12)),
        UpdatedAt = ParseTs(r.GetString(13)),
        AutoCreateWorkOrder = !r.IsDBNull(14) && r.GetInt32(14) != 0,
        DelayOnSeconds = r.GetInt32(15),
        DelayOffSeconds = r.GetInt32(16),
    };

    private static ScadaAlarmEvent MapEvent(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        RuleId = r.GetString(1),
        TagId = r.GetString(2),
        RuleName = r.GetString(3),
        Severity = r.GetString(4),
        AlarmType = r.GetString(5),
        State = r.GetString(6),
        ValueAtTrigger = r.GetDouble(7),
        ThresholdValue = r.GetDouble(8),
        TriggeredAt = ParseTs(r.GetString(9)),
        ClearedAt = ParseTsOrNull(r, 10),
        AcknowledgedAt = ParseTsOrNull(r, 11),
        AcknowledgedBy = r.IsDBNull(12) ? null : r.GetString(12),
        ShelvedUntil = ParseTsOrNull(r, 13),
        ShelvedBy = r.IsDBNull(14) ? null : r.GetString(14),
        ShelvedReason = r.IsDBNull(15) ? null : r.GetString(15),
        LastOccurrenceTime = !r.IsDBNull(16) ? ParseTs(r.GetString(16)) : ParseTs(r.GetString(9)), // Fallback to TriggeredAt
        OccurrenceCount = r.IsDBNull(17) ? 1 : r.GetInt32(17),
    };

    // ==================== Shelving / Suppression ====================

    /// <inheritdoc />
    public async Task<bool> ShelveAsync(long eventId, DateTimeOffset until, string? shelvedBy, string? reason, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET
                shelved_until = @Until,
                shelved_by = @By,
                shelved_reason = @Reason
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", eventId);
        cmd.Parameters.AddWithValue("@Until", Iso(until));
        cmd.Parameters.AddWithValue("@By", (object?)shelvedBy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@Reason", (object?)reason ?? DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> UnshelveAsync(long eventId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET
                shelved_until = NULL,
                shelved_by = NULL,
                shelved_reason = NULL
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", eventId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<List<ScadaAlarmEvent>> ClearExpiredShelvesAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();
        try
        {
            // Etkilenen olayları önce oku.
            using var selCmd = conn.CreateCommand();
            selCmd.CommandText = $"""
                SELECT {EventColumns} FROM alarm_events
                WHERE shelved_until IS NOT NULL AND shelved_until <= @Now
                   AND state IN ('ActiveUnack', 'ActiveAck', 'ClearedUnack', 'ClearedAck')
                """;
            selCmd.Parameters.AddWithValue("@Now", Iso(now));

            var expired = new List<ScadaAlarmEvent>();
            using (var reader = await selCmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    expired.Add(MapEvent(reader));
                }
            }

            // Raf kaldırma bayrağını temizle.
            using var updCmd = conn.CreateCommand();
            updCmd.CommandText = """
                UPDATE alarm_events SET
                    shelved_until = NULL,
                    shelved_by = NULL,
                    shelved_reason = NULL
                WHERE shelved_until IS NOT NULL AND shelved_until <= @Now
                """;
            updCmd.Parameters.AddWithValue("@Now", Iso(now));
            await updCmd.ExecuteNonQueryAsync(ct);

            tx.Commit();
            return expired;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    /// <inheritdoc />
    public async Task<bool> SuppressRuleAsync(
        string ruleId,
        DateTimeOffset until,
        string? suppressedBy,
        string? reason,
        CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_rules SET
                suppress_until = @Until,
                suppress_reason = @Reason,
                suppressed_by = @By,
                updated_at = @UpdatedAt
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", ruleId);
        cmd.Parameters.AddWithValue("@Until", Iso(until));
        cmd.Parameters.AddWithValue("@Reason", (object?)reason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@By", (object?)suppressedBy ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@UpdatedAt", Iso(DateTimeOffset.UtcNow));
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<bool> UnsuppressRuleAsync(string ruleId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_rules SET
                suppress_until = NULL,
                suppress_reason = NULL,
                suppressed_by = NULL,
                updated_at = @UpdatedAt
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", ruleId);
        cmd.Parameters.AddWithValue("@UpdatedAt", Iso(DateTimeOffset.UtcNow));
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    /// <inheritdoc />
    public async Task<List<string>> ClearExpiredSuppressionsAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var tx = conn.BeginTransaction();
        try
        {
            // Etkilenen kural ID'lerini oku.
            using var selCmd = conn.CreateCommand();
            selCmd.CommandText = """
                SELECT id FROM alarm_rules
                WHERE suppress_until IS NOT NULL AND suppress_until <= @Now
                """;
            selCmd.Parameters.AddWithValue("@Now", Iso(now));

            var expired = new List<string>();
            using (var reader = await selCmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    expired.Add(reader.GetString(0));
                }
            }

            // Bastırma bayrağını temizle.
            using var updCmd = conn.CreateCommand();
            updCmd.CommandText = """
                UPDATE alarm_rules SET
                    suppress_until = NULL,
                    suppress_reason = NULL,
                    suppressed_by = NULL,
                    updated_at = @Now2
                WHERE suppress_until IS NOT NULL AND suppress_until <= @Now
                """;
            updCmd.Parameters.AddWithValue("@Now", Iso(now));
            updCmd.Parameters.AddWithValue("@Now2", Iso(now));
            await updCmd.ExecuteNonQueryAsync(ct);

            tx.Commit();
            return expired;
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }
}
