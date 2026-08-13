using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Alarm;

/// <summary>
/// Background service that periodically checks unacknowledged alarms and
/// escalates them according to rule-defined escalation policies.
///
/// SCADA-grade escalation tiers:
///   1. Info (0–999)  → Warning (1000–1999) → Critical (2000–2999) → Safety (3000+)
///   2. Each tier has an escalation delay; when exceeded, the alarm severity auto-increases.
///   3. Re-notification: if the alarm remains unacknowledged after escalation,
///      it re-broadcasts at the ReNotifyInterval.
///
/// This runs on a fixed 5-second timer and is designed to be low-overhead
/// (single SQL query → in-memory comparison → single update per escalated alarm).
/// </summary>
public sealed class AlarmEscalationService : BackgroundService
{
    private readonly IAlarmEngine _alarmEngine;
    private readonly ISqliteConnectionFactory _db;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly IGatewayLeadership _leadership;
    private readonly ILogger<AlarmEscalationService> _logger;

    // Tracks the last time an alarm was re-notified (alarmId → last notify timestamp).
    // Intentionally not persisted — restart resets the re-notify clock which is acceptable
    // for SCADA operations where re-notify is a soft-prompt, not a hard guarantee.
    private readonly Dictionary<long, DateTimeOffset> _lastReNotify = new();

    public AlarmEscalationService(
        IAlarmEngine alarmEngine,
        ISqliteConnectionFactory db,
        IHubContext<EdgeHub> hub,
        IGatewayLeadership leadership,
        ILogger<AlarmEscalationService> logger)
    {
        _alarmEngine = alarmEngine;
        _db = db;
        _hub = hub;
        _leadership = leadership;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        _logger.LogInformation("Alarm escalation service started (5s interval)");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                if (_leadership.IsReady && _leadership.IsLeader)
                {
                    await EvaluateEscalationsAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Alarm escalation evaluation failed");
            }
        }

        _logger.LogInformation("Alarm escalation service stopped");
    }

    // ----------------------------------------------------------------
    // Core escalation logic
    // ----------------------------------------------------------------

    private async Task EvaluateEscalationsAsync(CancellationToken ct)
    {
        // Step 1: Load all rules that have escalation enabled.
        // This is intentionally done via IAlarmEngine to keep the rule model abstracted.
        var allRules = await _alarmEngine.GetAllRulesAsync(ct);
        var escalationRules = allRules
            .Where(r => r.EscalationEnabled && r.EscalationDelaySeconds > 0)
            .ToList();

        if (escalationRules.Count == 0)
            return; // Nothing to escalate — fast path

        // Step 2: Load all active (unacknowledged & acknowledged) alarms.
        var activeAlarms = await _alarmEngine.GetActiveAlarmsAsync(ct);

        var nowUtc = DateTimeOffset.UtcNow;

        foreach (var alarm in activeAlarms)
        {
            // Only escalate unacknowledged alarms (already ACK'd alarms are operator's responsibility)
            if (alarm.State != "Active")
                continue;

            var rule = escalationRules.FirstOrDefault(r => r.Id == alarm.RuleId);
            if (rule is null)
                continue;

            var age = (nowUtc - alarm.OccurredAt).TotalSeconds;

            // ------- Escalation tier check
            if (age >= rule.EscalationDelaySeconds && alarm.Severity < rule.MaxEscalationSeverity)
            {
                var newSeverity = GetNextEscalationSeverity(alarm.Severity, rule.MaxEscalationSeverity);

                if (newSeverity != alarm.Severity)
                {
                    await EscalateAlarmAsync(alarm, newSeverity, ct);
                    _logger.LogWarning(
                        "Alarm escalated: #{AlarmId} '{RuleName}' severity {OldSev}→{NewSev} (unacked for {Age:F0}s)",
                        alarm.Id, alarm.RuleName, alarm.Severity, newSeverity, age);
                }
            }

            // ------- Re-notification check
            if (rule.ReNotifyIntervalSeconds > 0)
            {
                var lastNotify = _lastReNotify.GetValueOrDefault(alarm.Id, alarm.OccurredAt);
                if ((nowUtc - lastNotify).TotalSeconds >= rule.ReNotifyIntervalSeconds)
                {
                    _lastReNotify[alarm.Id] = nowUtc;

                    await _hub.Clients.All.SendAsync("AlarmEscalated", new
                    {
                        alarm.Id,
                        alarm.RuleId,
                        alarm.TagId,
                        alarm.RuleName,
                        alarm.Severity,
                        alarm.State,
                        alarm.OccurredAt,
                        EscalatedAt = nowUtc,
                        UnacknowledgedDurationSeconds = age,
                        Message = $"ALARM ESCALATION: {alarm.RuleName} has been unacknowledged for {(int)age / 60} minutes"
                    }, ct);

                    _logger.LogInformation(
                        "Alarm re-notify: #{AlarmId} '{RuleName}' (sev={Severity}, unacked={Age:F0}s)",
                        alarm.Id, alarm.RuleName, alarm.Severity, age);
                }
            }
        }
    }

    // ----------------------------------------------------------------
    // Escalation helpers
    // ----------------------------------------------------------------

    /// <summary>
    /// Escalate an alarm's severity to the next tier.
    /// Writes directly to SQLite (bypasses IAlarmEngine since ACK-based escalation
    /// is a system operation, not a user action).
    /// </summary>
    private async Task EscalateAlarmAsync(AlarmInstance alarm, int newSeverity, CancellationToken ct)
    {
        using var conn = _db.CreateConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE AlarmInstances SET Severity = @NewSeverity WHERE Id = @Id";
        AddSqlParam(cmd, "@Id", alarm.Id);
        AddSqlParam(cmd, "@NewSeverity", (long)newSeverity);
        await cmd.ExecuteNonQueryAsync(ct);

        // Broadcast escalation event to all connected clients
        alarm.Severity = newSeverity;
        await _hub.Clients.All.SendAsync("AlarmEscalated", new
        {
            alarm.Id,
            alarm.RuleId,
            alarm.TagId,
            alarm.RuleName,
            Severity = newSeverity,
            alarm.State,
            alarm.OccurredAt,
            EscalatedAt = DateTimeOffset.UtcNow,
            Message = $"ALARM ESCALATED: {alarm.RuleName} severity increased to {newSeverity}"
        }, ct);
    }

    /// <summary>
    /// Returns the next severity tier above the current one, clamped to maxSeverity.
    ///
    /// Tier mapping:
    ///   < 1000 (Info)    → 1000 (Warning)
    ///   < 2000 (Warning) → 2000 (Critical)
    ///   < 3000 (Critical)→ 3000 (Safety)
    ///   3000+ (Safety)   → no further escalation
    /// </summary>
    private static int GetNextEscalationSeverity(int currentSeverity, int maxSeverity)
    {
        return currentSeverity switch
        {
            < 1000 => Math.Min(1000, maxSeverity),
            < 2000 => Math.Min(2000, maxSeverity),
            < 3000 => Math.Min(3000, maxSeverity),
            _ => currentSeverity // Already at Safety (3000+) — no further escalation
        };
    }

    private static void AddSqlParam(Microsoft.Data.Sqlite.SqliteCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
