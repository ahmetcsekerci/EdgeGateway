namespace EdgeGateway.Core.Models;

public enum IncidentState { Open, Investigating, Mitigated, Resolved, Closed }

public sealed class Incident
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public IncidentState State { get; set; } = IncidentState.Open;
    public List<long> AlarmIds { get; set; } = [];
    public string? AssetId { get; set; }
    public string? WorkOrderId { get; set; }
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

/// <summary>Fail-closed incident lifecycle. Alarm clearance never resolves an incident.</summary>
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

    public static void Transition(Incident incident, IncidentState next, string actor, DateTimeOffset now)
    {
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
        if (next == IncidentState.Resolved) incident.ResolvedAt = now;
        if (next == IncidentState.Closed) incident.ClosedAt = now;
        incident.Audit.Add(new(now, actor, "state-transition", $"{prior} -> {next}"));
    }
}
