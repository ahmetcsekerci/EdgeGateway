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
        "is_enabled, notify_email, suppress_until, suppress_reason, suppressed_by, suppressed_at, suppression_source, created_at, updated_at, " +
        "auto_create_work_order, delay_on_seconds, delay_off_seconds, description, message, asset_id, semantic_role, priority, ack_required, latched, configuration_version, archived_at";

    private const string EventColumns =
        "id, rule_id, tag_id, rule_name, severity, alarm_type, state, " +
        "value_at_trigger, threshold_value, triggered_at, cleared_at, " +
        "acknowledged_at, acknowledged_by, shelved_until, shelved_by, shelved_reason, shelved_at, " +
        "last_occurrence_time, occurrence_count, message_snapshot, unit_snapshot, quality_snapshot, asset_id_snapshot, semantic_role_snapshot";

    private readonly ISqliteConnectionFactory _db;

    public SqliteScadaAlarmRepository(ISqliteConnectionFactory db) => _db = db;

    // =============================== Kurallar ===============================

    /// <inheritdoc />
    public Task<List<ScadaAlarmRule>> GetRulesAsync(CancellationToken ct = default) =>
        QueryRulesAsync($"SELECT {RuleColumns} FROM alarm_rules ORDER BY tag_id, alarm_type", ct);

    /// <inheritdoc />
    public Task<List<ScadaAlarmRule>> GetEnabledRulesAsync(CancellationToken ct = default) =>
        QueryRulesAsync($"""
            SELECT {RuleColumns.Replace("tag_id", "CASE WHEN trim(tag_id)<>'' THEN tag_id ELSE COALESCE((SELECT t.TagId FROM Tags t WHERE t.AssetId=alarm_rules.asset_id AND t.SemanticRole=alarm_rules.semantic_role AND t.Enabled=1 ORDER BY t.Id LIMIT 1),'') END", StringComparison.Ordinal)}
            FROM alarm_rules WHERE is_enabled = 1 AND archived_at IS NULL
            """, ct);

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
                 created_at, updated_at, auto_create_work_order, delay_on_seconds, delay_off_seconds, description, message, asset_id, semantic_role, priority, ack_required, latched, configuration_version, archived_at)
            VALUES
                (@Id, @TagId, @Name, @Severity, @AlarmType, @Threshold, @Deadband,
                 @IsEnabled, @NotifyEmail, NULL, NULL, NULL,
                 @CreatedAt, @UpdatedAt, @AutoCreateWorkOrder, @DelayOn, @DelayOff, @Description, @Message, @AssetId, @SemanticRole, @Priority, @AckRequired, @Latched, @ConfigurationVersion, @ArchivedAt)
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
                description = excluded.description, message = excluded.message,
                asset_id = excluded.asset_id, semantic_role = excluded.semantic_role, priority = excluded.priority,
                ack_required = excluded.ack_required, latched = excluded.latched,
                configuration_version = alarm_rules.configuration_version + 1, archived_at = excluded.archived_at,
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
        cmd.Parameters.AddWithValue("@Description", rule.Description);
        cmd.Parameters.AddWithValue("@Message", rule.Message);
        cmd.Parameters.AddWithValue("@AssetId", (object?)rule.AssetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@SemanticRole", (object?)rule.SemanticRole ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@Priority", rule.Priority);
        cmd.Parameters.AddWithValue("@AckRequired", rule.AcknowledgementRequired ? 1 : 0);
        cmd.Parameters.AddWithValue("@Latched", rule.Latched ? 1 : 0);
        cmd.Parameters.AddWithValue("@ConfigurationVersion", Math.Max(1, rule.ConfigurationVersion));
        cmd.Parameters.AddWithValue("@ArchivedAt", (object?)IsoOrNull(rule.ArchivedAt) ?? DBNull.Value);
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
        cmd.CommandText = """
            UPDATE alarm_rules SET is_enabled=0, archived_at=@At, updated_at=@At
            WHERE id=@Id AND EXISTS(SELECT 1 FROM alarm_events WHERE rule_id=@Id);
            DELETE FROM alarm_rules WHERE id=@Id AND NOT EXISTS(SELECT 1 FROM alarm_events WHERE rule_id=@Id);
            """;
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@At", Iso(DateTimeOffset.UtcNow));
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

    public async Task PopulateActivationSnapshotAsync(ScadaAlarmRule rule, ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        evt.MessageSnapshot = string.IsNullOrWhiteSpace(rule.Message) ? (string.IsNullOrWhiteSpace(rule.Description) ? rule.Name : rule.Description) : rule.Message;
        evt.AssetIdSnapshot = rule.AssetId; evt.SemanticRoleSnapshot = rule.SemanticRole;
        using var conn = _db.CreateConnection(); conn.Open(); using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Unit,AssetId,SemanticRole FROM Tags WHERE TagId=@Tag AND Enabled=1 LIMIT 1";
        cmd.Parameters.AddWithValue("@Tag", evt.TagId); using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct)) { evt.UnitSnapshot=reader.GetString(0); evt.AssetIdSnapshot=reader.IsDBNull(1)?evt.AssetIdSnapshot:reader.GetString(1); evt.SemanticRoleSnapshot=reader.IsDBNull(2)?evt.SemanticRoleSnapshot:reader.GetString(2); }
    }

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
                 acknowledged_at, acknowledged_by, last_occurrence_time, occurrence_count, message_snapshot, unit_snapshot, quality_snapshot, asset_id_snapshot, semantic_role_snapshot)
            VALUES
                (@RuleId, @TagId, @RuleName, @Severity, @AlarmType, @State,
                 @ValueAtTrigger, @ThresholdValue, @TriggeredAt, @ClearedAt,
                 @AcknowledgedAt, @AcknowledgedBy, @LastOccurrenceTime, @OccurrenceCount, @MessageSnapshot, @UnitSnapshot, @QualitySnapshot, @AssetIdSnapshot, @SemanticRoleSnapshot);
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
        cmd.Parameters.AddWithValue("@MessageSnapshot", evt.MessageSnapshot);
        cmd.Parameters.AddWithValue("@UnitSnapshot", evt.UnitSnapshot);
        cmd.Parameters.AddWithValue("@QualitySnapshot", (object?)evt.QualitySnapshot ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@AssetIdSnapshot", (object?)evt.AssetIdSnapshot ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@SemanticRoleSnapshot", (object?)evt.SemanticRoleSnapshot ?? DBNull.Value);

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
                     acknowledged_at, acknowledged_by, last_occurrence_time, occurrence_count, message_snapshot, unit_snapshot, quality_snapshot, asset_id_snapshot, semantic_role_snapshot)
                VALUES
                    (@RuleId, @TagId, @RuleName, @Severity, @AlarmType, @State,
                     @ValueAtTrigger, @ThresholdValue, @TriggeredAt, @ClearedAt,
                     @AcknowledgedAt, @AcknowledgedBy, @LastOccurrenceTime, @OccurrenceCount, @MessageSnapshot, @UnitSnapshot, @QualitySnapshot, @AssetIdSnapshot, @SemanticRoleSnapshot);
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
            var pMessageSnapshot = cmd.Parameters.Add("@MessageSnapshot", SqliteType.Text);
            var pUnitSnapshot = cmd.Parameters.Add("@UnitSnapshot", SqliteType.Text);
            var pQualitySnapshot = cmd.Parameters.Add("@QualitySnapshot", SqliteType.Integer);
            var pAssetIdSnapshot = cmd.Parameters.Add("@AssetIdSnapshot", SqliteType.Text);
            var pSemanticRoleSnapshot = cmd.Parameters.Add("@SemanticRoleSnapshot", SqliteType.Text);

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
                pMessageSnapshot.Value = evt.MessageSnapshot; pUnitSnapshot.Value = evt.UnitSnapshot;
                pQualitySnapshot.Value = (object?)evt.QualitySnapshot ?? DBNull.Value;
                pAssetIdSnapshot.Value = (object?)evt.AssetIdSnapshot ?? DBNull.Value;
                pSemanticRoleSnapshot.Value = (object?)evt.SemanticRoleSnapshot ?? DBNull.Value;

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
        using var conn = _db.CreateConnection(); conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE alarm_events SET state=CASE state WHEN 'ActiveUnack' THEN 'ActiveAck' ELSE 'ClearedAck' END,
              acknowledged_at=@At, acknowledged_by=@By
            WHERE id=@Id AND state IN ('ActiveUnack','ClearedUnack')
            """;
        cmd.Parameters.AddWithValue("@Id", id); cmd.Parameters.AddWithValue("@At", Iso(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("@By", string.IsNullOrWhiteSpace(acknowledgedBy) ? "operator" : acknowledgedBy);
        await cmd.ExecuteNonQueryAsync(ct);
        return await GetEventByIdAsync(id, ct);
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
        SuppressedBy = r.IsDBNull(11) ? null : r.GetString(11), SuppressedAt=ParseTsOrNull(r,12), SuppressionSource=r.IsDBNull(13)?null:r.GetString(13),
        CreatedAt = ParseTs(r.GetString(14)), UpdatedAt = ParseTs(r.GetString(15)),
        AutoCreateWorkOrder = !r.IsDBNull(16) && r.GetInt32(16) != 0, DelayOnSeconds = r.GetInt32(17), DelayOffSeconds = r.GetInt32(18),
        Description = r.GetString(19), Message = r.GetString(20), AssetId = r.IsDBNull(21) ? null : r.GetString(21), SemanticRole = r.IsDBNull(22) ? null : r.GetString(22),
        Priority = r.GetInt32(23), AcknowledgementRequired = r.GetInt32(24) != 0, Latched = r.GetInt32(25) != 0, ConfigurationVersion = r.GetInt32(26), ArchivedAt = ParseTsOrNull(r, 27),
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
        ShelvedReason = r.IsDBNull(15) ? null : r.GetString(15), ShelvedAt=ParseTsOrNull(r,16),
        LastOccurrenceTime = !r.IsDBNull(17) ? ParseTs(r.GetString(17)) : ParseTs(r.GetString(9)), OccurrenceCount = r.IsDBNull(18) ? 1 : r.GetInt32(18),
        MessageSnapshot = r.GetString(19), UnitSnapshot = r.GetString(20), QualitySnapshot = r.IsDBNull(21) ? null : r.GetInt32(21),
        AssetIdSnapshot = r.IsDBNull(22) ? null : r.GetString(22), SemanticRoleSnapshot = r.IsDBNull(23) ? null : r.GetString(23),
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
                shelved_at = @At,
                shelved_reason = @Reason
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", eventId);
        cmd.Parameters.AddWithValue("@Until", Iso(until));
        cmd.Parameters.AddWithValue("@At", Iso(DateTimeOffset.UtcNow));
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
                suppressed_by = @By, suppressed_at=@At, suppression_source='Operator',
                updated_at = @UpdatedAt
            WHERE id = @Id
            """;
        cmd.Parameters.AddWithValue("@Id", ruleId);
        cmd.Parameters.AddWithValue("@Until", Iso(until));
        cmd.Parameters.AddWithValue("@At", Iso(DateTimeOffset.UtcNow));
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
