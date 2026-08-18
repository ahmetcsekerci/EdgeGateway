namespace EdgeGateway.Core.Models;

public enum IncidentState { Open, Investigating, Mitigated, Resolved, Closed }

/// <summary>
/// Operational incident that correlates one or more alarm occurrences with the
/// maintenance work required to return the asset to a known-good condition.
/// Alarm return-to-normal never resolves an incident by itself.
/// </summary>
public sealed class Incident
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public IncidentState State { get; set; } = IncidentState.Open;
    public List<long> AlarmIds { get; set; } = [];
    public string? AssetId { get; set; }
    public List<string> WorkOrderIds { get; set; } = [];
    public string? RootCause { get; set; }
    public string? Resolution { get; set; }
    public string? DowntimeCategory { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public List<IncidentAuditEntry> Audit { get; set; } = [];
}

public sealed record IncidentAuditEntry(DateTimeOffset At, string Actor, string Action, string? Detail);

/// <summary>
/// Fail-closed incident lifecycle. Process alarm clearance is evidence used by
/// the orchestration service, not an implicit incident transition.
/// </summary>
public static class IncidentLifecycle
{
    public static bool CanTransition(IncidentState from, IncidentState to) => (from, to) switch
    {
        (IncidentState.Open, IncidentState.Investigating) => true,
        (IncidentState.Open, IncidentState.Mitigated) => true,
        (IncidentState.Investigating, IncidentState.Mitigated) => true,
        (IncidentState.Investigating, IncidentState.Resolved) => true,
        (IncidentState.Mitigated, IncidentState.Investigating) => true,
        (IncidentState.Mitigated, IncidentState.Resolved) => true,
        (IncidentState.Resolved, IncidentState.Closed) => true,
        _ => from == to
    };

    public static void LinkAlarm(Incident incident, long alarmId, string actor, DateTimeOffset now)
    {
        EnsureMutable(incident);
        if (alarmId <= 0) throw new ArgumentOutOfRangeException(nameof(alarmId));
        if (incident.AlarmIds.Contains(alarmId)) return;
        incident.AlarmIds.Add(alarmId);
        incident.UpdatedAt = now;
        incident.Audit.Add(new(now, NormalizeActor(actor), "alarm-linked", alarmId.ToString()));
    }

    public static void LinkWorkOrder(Incident incident, string workOrderId, string actor, DateTimeOffset now)
    {
        EnsureMutable(incident);
        if (string.IsNullOrWhiteSpace(workOrderId)) throw new ArgumentException("Work order id is required.", nameof(workOrderId));
        workOrderId = workOrderId.Trim();
        if (incident.WorkOrderIds.Contains(workOrderId, StringComparer.OrdinalIgnoreCase)) return;
        incident.WorkOrderIds.Add(workOrderId);
        incident.UpdatedAt = now;
        incident.Audit.Add(new(now, NormalizeActor(actor), "work-order-linked", workOrderId));
    }

    public static void UpdateDiagnosis(
        Incident incident,
        string? rootCause,
        string? resolution,
        string? downtimeCategory,
        string actor,
        DateTimeOffset now)
    {
        EnsureMutable(incident);
        incident.RootCause = NormalizeOptional(rootCause);
        incident.Resolution = NormalizeOptional(resolution);
        incident.DowntimeCategory = NormalizeOptional(downtimeCategory);
        incident.UpdatedAt = now;
        incident.Audit.Add(new(now, NormalizeActor(actor), "diagnosis-updated", null));
    }

    public static void Transition(Incident incident, IncidentState next, string actor, DateTimeOffset now, string? detail = null)
    {
        if (incident.State == next) return;
        EnsureMutable(incident);
        if (!CanTransition(incident.State, next))
            throw new InvalidOperationException($"Incident transition {incident.State} -> {next} is not allowed.");
        if (next is IncidentState.Resolved or IncidentState.Closed &&
            (string.IsNullOrWhiteSpace(incident.RootCause) || string.IsNullOrWhiteSpace(incident.Resolution)))
            throw new InvalidOperationException("Root cause and resolution are required before resolution or closure.");
        if (next == IncidentState.Closed && string.IsNullOrWhiteSpace(incident.DowntimeCategory))
            throw new InvalidOperationException("Downtime category is required before closure.");

        var prior = incident.State;
        incident.State = next;
        incident.UpdatedAt = now;
        if (next == IncidentState.Resolved) incident.ResolvedAt ??= now;
        if (next == IncidentState.Closed) incident.ClosedAt = now;
        incident.Audit.Add(new(now, NormalizeActor(actor), "state-transition",
            string.IsNullOrWhiteSpace(detail) ? $"{prior} -> {next}" : $"{prior} -> {next}: {detail.Trim()}"));
    }

    private static void EnsureMutable(Incident incident)
    {
        if (incident.State == IncidentState.Closed)
            throw new InvalidOperationException("Closed incident cannot be modified.");
    }

    private static string NormalizeActor(string actor) =>
        string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
