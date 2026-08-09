using System.Collections.Concurrent;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Alarm;

/// <summary>
/// In-memory + SQLite destekli alarm motoru. Etiket değerlerini kurallara göre
/// değerlendirir, alarm durum geçişlerini yönetir ve SignalR üzerinden
/// istemcilere canlı olay bildirimi yapar.
/// </summary>
public sealed class AlarmEngine : IAlarmEngine
{
    private readonly ISqliteConnectionFactory _db;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<AlarmEngine> _logger;

    // Kural koşulunun ne kadar süredir geçerli olduğunu takip eden sayaç.
    // Key: RuleId_TagId
    private readonly ConcurrentDictionary<string, DateTimeOffset> _conditionActiveSince = new();

    public AlarmEngine(ISqliteConnectionFactory db, IHubContext<EdgeHub> hub, ILogger<AlarmEngine> logger)
    {
        _db = db;
        _hub = hub;
        _logger = logger;
    }

    // ------------------------------------------------------ Evaluate

    /// <inheritdoc />
    public async Task EvaluateAsync(TagValue tagValue, CancellationToken ct = default)
    {
        var rules = await GetRulesForTagAsync(tagValue.TagId, ct);
        foreach (var rule in rules)
        {
            var triggered = EvaluateCondition(rule, tagValue.Value);
            var key = $"{rule.Id}_{tagValue.TagId}";

            if (triggered)
            {
                // Koşul geçerli — süre sayacını kontrol et
                if (!_conditionActiveSince.TryGetValue(key, out var since))
                {
                    since = tagValue.Timestamp;
                    _conditionActiveSince[key] = since;
                }

                var elapsed = (tagValue.Timestamp - since).TotalSeconds;
                if (elapsed >= rule.DelaySeconds)
                {
                    // Aktif alarm var mı kontrol et
                    var existing = await GetActiveAlarmForRuleAsync(rule.Id, tagValue.TagId, ct);
                    if (existing is null)
                    {
                        await CreateAlarmAsync(rule, tagValue, ct);
                    }
                }
            }
            else
            {
                // Koşul geçersiz — sayaçları ve alarmları temizle
                if (_conditionActiveSince.TryRemove(key, out _))
                {
                    // Aktif alarmı temizle
                    await ClearActiveAlarmAsync(rule.Id, tagValue.TagId, tagValue.Timestamp, ct);
                }

                // Histerezis kontrolü: eğer koşul sağlanmıyorsa ve histerezis varsa,
                // tetiklenmiş alarmın temizlenmesi gerekir
                var activeAlarm = await GetActiveAlarmForRuleAsync(rule.Id, tagValue.TagId, ct);
                if (activeAlarm is not null && !IsWithinHysteresis(rule, tagValue.Value))
                {
                    _conditionActiveSince.TryRemove(key, out _);
                    await ClearActiveAlarmAsync(rule.Id, tagValue.TagId, tagValue.Timestamp, ct);
                }
            }
        }
    }

    // ------------------------------------------------------ Rule CRUD

    /// <inheritdoc />
    public async Task<List<AlarmRule>> GetAllRulesAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, TagId, Name, ConditionType, Operator, Threshold, Hysteresis, DelaySeconds, Severity, Enabled, Description, CreatedAt, UpdatedAt FROM AlarmRules ORDER BY Severity DESC, Id";
        var rules = new List<AlarmRule>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rules.Add(MapAlarmRule(reader));
        }
        return rules;
    }

    /// <inheritdoc />
    public async Task<AlarmRule?> GetRuleByIdAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, TagId, Name, ConditionType, Operator, Threshold, Hysteresis, DelaySeconds, Severity, Enabled, Description, CreatedAt, UpdatedAt FROM AlarmRules WHERE Id = @Id";
        AddParameter(cmd, "@Id", id);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            return MapAlarmRule(reader);
        }
        return null;
    }

    /// <inheritdoc />
    public async Task<long> AddRuleAsync(AlarmRule rule, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AlarmRules (TagId, Name, ConditionType, Operator, Threshold, Hysteresis, DelaySeconds, Severity, Enabled, Description, CreatedAt, UpdatedAt)
            VALUES (@TagId, @Name, @ConditionType, @Operator, @Threshold, @Hysteresis, @DelaySeconds, @Severity, @Enabled, @Description, @CreatedAt, @UpdatedAt);
            SELECT last_insert_rowid();
            """;
        AddParameter(cmd, "@TagId", rule.TagId);
        AddParameter(cmd, "@Name", rule.Name);
        AddParameter(cmd, "@ConditionType", rule.ConditionType);
        AddParameter(cmd, "@Operator", rule.Operator);
        AddParameter(cmd, "@Threshold", rule.Threshold);
        AddParameter(cmd, "@Hysteresis", rule.Hysteresis);
        AddParameter(cmd, "@DelaySeconds", rule.DelaySeconds);
        AddParameter(cmd, "@Severity", rule.Severity);
        AddParameter(cmd, "@Enabled", rule.Enabled ? 1L : 0L);
        AddParameter(cmd, "@Description", rule.Description);
        AddParameter(cmd, "@CreatedAt", rule.CreatedAt.ToString("O"));
        AddParameter(cmd, "@UpdatedAt", rule.UpdatedAt.ToString("O"));
        var result = await cmd.ExecuteScalarAsync(ct);
        return (long)result!;
    }

    /// <inheritdoc />
    public async Task<bool> UpdateRuleAsync(AlarmRule rule, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AlarmRules SET TagId=@TagId, Name=@Name, ConditionType=@ConditionType, Operator=@Operator,
                Threshold=@Threshold, Hysteresis=@Hysteresis, DelaySeconds=@DelaySeconds,
                Severity=@Severity, Enabled=@Enabled, Description=@Description, UpdatedAt=@UpdatedAt
            WHERE Id=@Id
            """;
        AddParameter(cmd, "@Id", rule.Id);
        AddParameter(cmd, "@TagId", rule.TagId);
        AddParameter(cmd, "@Name", rule.Name);
        AddParameter(cmd, "@ConditionType", rule.ConditionType);
        AddParameter(cmd, "@Operator", rule.Operator);
        AddParameter(cmd, "@Threshold", rule.Threshold);
        AddParameter(cmd, "@Hysteresis", rule.Hysteresis);
        AddParameter(cmd, "@DelaySeconds", rule.DelaySeconds);
        AddParameter(cmd, "@Severity", rule.Severity);
        AddParameter(cmd, "@Enabled", rule.Enabled ? 1L : 0L);
        AddParameter(cmd, "@Description", rule.Description);
        AddParameter(cmd, "@UpdatedAt", rule.UpdatedAt.ToString("O"));
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteRuleAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AlarmRules WHERE Id = @Id";
        AddParameter(cmd, "@Id", id);
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows > 0;
    }

    // ------------------------------------------------------ Alarm Instances

    /// <inheritdoc />
    public async Task<List<AlarmInstance>> GetActiveAlarmsAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, RuleId, TagId, RuleName, Severity, State, TriggerValue, ThresholdValue, OccurredAt, AcknowledgedAt, AcknowledgedBy, ClearedAt FROM AlarmInstances WHERE State IN ('Active','Acknowledged') ORDER BY Severity DESC, OccurredAt DESC";
        return await ReadAlarmsAsync(cmd, ct);
    }

    /// <inheritdoc />
    public async Task<List<AlarmInstance>> GetAlarmHistoryAsync(int limit = 100, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, RuleId, TagId, RuleName, Severity, State, TriggerValue, ThresholdValue, OccurredAt, AcknowledgedAt, AcknowledgedBy, ClearedAt FROM AlarmInstances ORDER BY OccurredAt DESC LIMIT @Limit";
        AddParameter(cmd, "@Limit", (long)limit);
        return await ReadAlarmsAsync(cmd, ct);
    }

    /// <inheritdoc />
    public async Task<AlarmInstance?> GetAlarmByIdAsync(long id, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, RuleId, TagId, RuleName, Severity, State, TriggerValue, ThresholdValue, OccurredAt, AcknowledgedAt, AcknowledgedBy, ClearedAt FROM AlarmInstances WHERE Id = @Id";
        AddParameter(cmd, "@Id", id);
        var alarms = await ReadAlarmsAsync(cmd, ct);
        return alarms.FirstOrDefault();
    }

    /// <inheritdoc />
    public async Task<bool> AcknowledgeAlarmAsync(long id, string? acknowledgedBy, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AlarmInstances SET State='Acknowledged', AcknowledgedAt=@AcknowledgedAt, AcknowledgedBy=@AcknowledgedBy WHERE Id=@Id AND State='Active'";
        AddParameter(cmd, "@Id", id);
        AddParameter(cmd, "@AcknowledgedAt", DateTimeOffset.UtcNow.ToString("O"));
        AddParameter(cmd, "@AcknowledgedBy", (object?)acknowledgedBy ?? DBNull.Value);
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        return rows > 0;
    }

    /// <inheritdoc />
    public async Task<AlarmSummary> GetAlarmSummaryAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        conn.Open();

        var summary = new AlarmSummary();

        // Active alarms by severity
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT 
                    COUNT(CASE WHEN Severity >= 3000 AND State IN ('Active','Acknowledged') THEN 1 END) AS Critical,
                    COUNT(CASE WHEN Severity >= 2000 AND Severity < 3000 AND State IN ('Active','Acknowledged') THEN 1 END) AS Warning,
                    COUNT(CASE WHEN Severity < 2000 AND State IN ('Active','Acknowledged') THEN 1 END) AS Info,
                    COUNT(CASE WHEN State IN ('Active','Acknowledged') AND AcknowledgedAt IS NULL THEN 1 END) AS Unacknowledged
                FROM AlarmInstances
                WHERE State IN ('Active','Acknowledged')
                """;
            using var reader = await cmd.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
            {
                summary.CriticalActive = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
                summary.WarningActive = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                summary.InfoActive = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
                summary.Unacknowledged = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
            }
        }

        // Total alarms today
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COUNT(*) FROM AlarmInstances
                WHERE OccurredAt >= @Today
                """;
            var p = cmd.CreateParameter();
            p.ParameterName = "@Today";
            p.Value = DateTimeOffset.UtcNow.Date.ToString("O");
            cmd.Parameters.Add(p);
            var result = await cmd.ExecuteScalarAsync(ct);
            summary.TotalToday = result is long l ? (int)l : 0;
        }

        return summary;
    }

    // ------------------------------------------------------ Private helpers

    private async Task<List<AlarmRule>> GetRulesForTagAsync(string tagId, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, TagId, Name, ConditionType, Operator, Threshold, Hysteresis, DelaySeconds, Severity, Enabled, Description, CreatedAt, UpdatedAt FROM AlarmRules WHERE TagId = @TagId AND Enabled = 1";
        AddParameter(cmd, "@TagId", tagId);
        var rules = new List<AlarmRule>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rules.Add(MapAlarmRule(reader));
        }
        return rules;
    }

    private static bool EvaluateCondition(AlarmRule rule, double value)
    {
        return rule.Operator switch
        {
            "GreaterThan" => value > rule.Threshold,
            "GreaterThanOrEqual" => value >= rule.Threshold,
            "LessThan" => value < rule.Threshold,
            "LessThanOrEqual" => value <= rule.Threshold,
            "Equals" => Math.Abs(value - rule.Threshold) < 0.0001,
            _ => false,
        };
    }

    private static bool IsWithinHysteresis(AlarmRule rule, double value)
    {
        if (rule.Hysteresis <= 0) return false;
        return Math.Abs(value - rule.Threshold) <= rule.Hysteresis;
    }

    private async Task<AlarmInstance?> GetActiveAlarmForRuleAsync(long ruleId, string tagId, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, RuleId, TagId, RuleName, Severity, State, TriggerValue, ThresholdValue, OccurredAt, AcknowledgedAt, AcknowledgedBy, ClearedAt FROM AlarmInstances WHERE RuleId=@RuleId AND TagId=@TagId AND State IN ('Active','Acknowledged') ORDER BY OccurredAt DESC LIMIT 1";
        AddParameter(cmd, "@RuleId", ruleId);
        AddParameter(cmd, "@TagId", tagId);
        var alarms = await ReadAlarmsAsync(cmd, ct);
        return alarms.FirstOrDefault();
    }

    private async Task CreateAlarmAsync(AlarmRule rule, TagValue tagValue, CancellationToken ct)
    {
        var alarm = new AlarmInstance
        {
            RuleId = rule.Id,
            TagId = tagValue.TagId,
            RuleName = rule.Name,
            Severity = rule.Severity,
            State = "Active",
            TriggerValue = tagValue.Value,
            ThresholdValue = rule.Threshold,
            OccurredAt = tagValue.Timestamp,
        };

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AlarmInstances (RuleId, TagId, RuleName, Severity, State, TriggerValue, ThresholdValue, OccurredAt)
            VALUES (@RuleId, @TagId, @RuleName, @Severity, @State, @TriggerValue, @ThresholdValue, @OccurredAt);
            SELECT last_insert_rowid();
            """;
        AddParameter(cmd, "@RuleId", alarm.RuleId);
        AddParameter(cmd, "@TagId", alarm.TagId);
        AddParameter(cmd, "@RuleName", alarm.RuleName);
        AddParameter(cmd, "@Severity", (long)alarm.Severity);
        AddParameter(cmd, "@State", alarm.State);
        AddParameter(cmd, "@TriggerValue", alarm.TriggerValue);
        AddParameter(cmd, "@ThresholdValue", alarm.ThresholdValue);
        AddParameter(cmd, "@OccurredAt", alarm.OccurredAt.ToString("O"));
        var id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        alarm.Id = id;

        _logger.LogWarning("Alarm triggered: {RuleName} on {TagId} (value={Value}, threshold={Threshold}, severity={Severity})",
            rule.Name, tagValue.TagId, tagValue.Value, rule.Threshold, rule.Severity);

        // SignalR broadcast
        await _hub.Clients.All.SendAsync("AlarmTriggered", alarm, ct);
    }

    private async Task ClearActiveAlarmAsync(long ruleId, string tagId, DateTimeOffset clearedAt, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AlarmInstances SET State='Cleared', ClearedAt=@ClearedAt WHERE RuleId=@RuleId AND TagId=@TagId AND State IN ('Active','Acknowledged')";
        AddParameter(cmd, "@RuleId", ruleId);
        AddParameter(cmd, "@TagId", tagId);
        AddParameter(cmd, "@ClearedAt", clearedAt.ToString("O"));
        var rows = await cmd.ExecuteNonQueryAsync(ct);
        if (rows > 0)
        {
            _logger.LogInformation("Alarm cleared: RuleId={RuleId}, TagId={TagId}", ruleId, tagId);
            await _hub.Clients.All.SendAsync(
                "AlarmCleared",
                new AlarmClearedDto { RuleId = ruleId, TagId = tagId, ClearedAt = clearedAt },
                ct);
        }
    }

    private static async Task<List<AlarmInstance>> ReadAlarmsAsync(Microsoft.Data.Sqlite.SqliteCommand cmd, CancellationToken ct)
    {
        var alarms = new List<AlarmInstance>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            alarms.Add(MapAlarmInstance(reader));
        }
        return alarms;
    }

    private static AlarmRule MapAlarmRule(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        return new AlarmRule
        {
            Id = reader.GetInt64(0),
            TagId = reader.GetString(1),
            Name = reader.GetString(2),
            ConditionType = reader.GetString(3),
            Operator = reader.GetString(4),
            Threshold = reader.GetDouble(5),
            Hysteresis = reader.GetDouble(6),
            DelaySeconds = reader.GetInt32(7),
            Severity = reader.GetInt32(8),
            Enabled = reader.GetInt64(9) == 1,
            Description = reader.GetString(10),
            CreatedAt = DateTimeOffset.Parse(reader.GetString(11)),
            UpdatedAt = DateTimeOffset.Parse(reader.GetString(12)),
        };
    }

    private static AlarmInstance MapAlarmInstance(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        return new AlarmInstance
        {
            Id = reader.GetInt64(0),
            RuleId = reader.GetInt64(1),
            TagId = reader.GetString(2),
            RuleName = reader.GetString(3),
            Severity = reader.GetInt32(4),
            State = reader.GetString(5),
            TriggerValue = reader.GetDouble(6),
            ThresholdValue = reader.GetDouble(7),
            OccurredAt = DateTimeOffset.Parse(reader.GetString(8)),
            AcknowledgedAt = !reader.IsDBNull(9) ? DateTimeOffset.Parse(reader.GetString(9)) : null,
            AcknowledgedBy = !reader.IsDBNull(10) ? reader.GetString(10) : null,
            ClearedAt = !reader.IsDBNull(11) ? DateTimeOffset.Parse(reader.GetString(11)) : null,
        };
    }

    /// <inheritdoc />
    public async Task<bool> ShelveAlarmAsync(long alarmInstanceId, string shelvedBy, TimeSpan duration, string? comment, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var until = now + duration;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AlarmInstances
            SET ShelvedUntil = @ShelvedUntil, ShelvedBy = @ShelvedBy, ShelvedComment = @ShelvedComment
            WHERE Id = @Id AND State IN ('Active', 'Acknowledged')
            """;
        AddParameter(cmd, "@Id", alarmInstanceId);
        AddParameter(cmd, "@ShelvedUntil", until.ToString("O"));
        AddParameter(cmd, "@ShelvedBy", shelvedBy);
        AddParameter(cmd, "@ShelvedComment", (object?)comment ?? DBNull.Value);
        var rows = await cmd.ExecuteNonQueryAsync(ct);

        if (rows > 0)
        {
            _logger.LogInformation("Alarm {AlarmId} shelved by {User} until {Until}", alarmInstanceId, shelvedBy, until);
            await _hub.Clients.All.SendAsync("AlarmShelved", new { Id = alarmInstanceId, ShelvedUntil = until, ShelvedBy = shelvedBy }, ct);
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<bool> SuppressAlarmRuleAsync(long ruleId, TimeSpan duration, string? suppressedBy, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var until = now + duration;

        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AlarmRules
            SET SuppressedUntil = @SuppressedUntil, SuppressedBy = @SuppressedBy
            WHERE Id = @Id
            """;
        AddParameter(cmd, "@Id", ruleId);
        AddParameter(cmd, "@SuppressedUntil", until.ToString("O"));
        AddParameter(cmd, "@SuppressedBy", (object?)suppressedBy ?? DBNull.Value);
        var rows = await cmd.ExecuteNonQueryAsync(ct);

        if (rows > 0)
        {
            _logger.LogInformation("Alarm rule {RuleId} suppressed by {User} until {Until}", ruleId, suppressedBy, until);
            await _hub.Clients.All.SendAsync("AlarmRuleSuppressed", new { RuleId = ruleId, SuppressedUntil = until, SuppressedBy = suppressedBy }, ct);
            return true;
        }

        return false;
    }

    private static void AddParameter(Microsoft.Data.Sqlite.SqliteCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
    }
}
