using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Alarm motoru sözleşmesi. Etiket değerlerini kurallara göre değerlendirir,
/// alarm durumlarını yönetir ve CRUD işlemlerini sağlar.
/// </summary>
public interface IAlarmEngine
{
    /// <summary>Yeni bir etiket değerini tüm etkin kurallara göre değerlendirir.</summary>
    Task EvaluateAsync(TagValue tagValue, CancellationToken ct = default);

    // -- Rule CRUD ---
    Task<List<AlarmRule>> GetAllRulesAsync(CancellationToken ct = default);
    Task<AlarmRule?> GetRuleByIdAsync(long id, CancellationToken ct = default);
    Task<long> AddRuleAsync(AlarmRule rule, CancellationToken ct = default);
    Task<bool> UpdateRuleAsync(AlarmRule rule, CancellationToken ct = default);
    Task<bool> DeleteRuleAsync(long id, CancellationToken ct = default);

    // -- Alarm instances ---
    Task<List<AlarmInstance>> GetActiveAlarmsAsync(CancellationToken ct = default);
    Task<List<AlarmInstance>> GetAlarmHistoryAsync(int limit = 100, CancellationToken ct = default);
    Task<AlarmInstance?> GetAlarmByIdAsync(long id, CancellationToken ct = default);
    Task<bool> AcknowledgeAlarmAsync(long id, string? acknowledgedBy, CancellationToken ct = default);

    // -- Alarm shelving / suppression (ISA-18.2 Phase 1) ---
    Task<bool> ShelveAlarmAsync(long alarmId, string shelvedBy, TimeSpan duration, string? reason, CancellationToken ct = default);
    Task<bool> SuppressAlarmRuleAsync(long ruleId, TimeSpan duration, string? reason, CancellationToken ct = default);

    // -- Alarm summary ---
    Task<AlarmSummary> GetAlarmSummaryAsync(CancellationToken ct = default);
}
