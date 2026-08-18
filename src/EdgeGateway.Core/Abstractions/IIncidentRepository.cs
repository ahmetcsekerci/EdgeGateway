using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Durable incident correlation store. Alarm/work-order links and audit entries
/// are persisted together with the incident so traceability survives restart and HA takeover.
/// </summary>
public interface IIncidentRepository
{
    Task<List<Incident>> GetAllAsync(
        IncidentState? state = null,
        string? assetId = null,
        CancellationToken ct = default);

    Task<Incident?> GetByIdAsync(string id, CancellationToken ct = default);

    /// <summary>Returns the incident already owning this alarm occurrence, if any.</summary>
    Task<Incident?> FindByAlarmAsync(long alarmId, CancellationToken ct = default);

    /// <summary>
    /// Returns the newest non-terminal incident containing an occurrence from the
    /// same canonical alarm rule. Used to correlate a re-armed rule without opening
    /// parallel incidents for the same unresolved operational problem.
    /// </summary>
    Task<Incident?> FindActiveByAlarmRuleAsync(string alarmRuleId, CancellationToken ct = default);

    Task<Incident> CreateAsync(Incident incident, CancellationToken ct = default);
    Task<Incident?> UpdateAsync(Incident incident, CancellationToken ct = default);
}
