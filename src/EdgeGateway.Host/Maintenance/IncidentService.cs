using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Maintenance;

public sealed class IncidentMaintenanceResult
{
    public Incident Incident { get; set; } = new();
    public WorkOrder WorkOrder { get; set; } = new();
}

/// <summary>
/// P16 operational correlation boundary: Alarm -> Incident -> Maintenance.
/// The incident is the durable unit of investigation; alarm clearance alone
/// never closes it and maintenance completion is explicitly verified.
/// </summary>
public sealed class IncidentService
{
    private readonly IIncidentRepository _incidents;
    private readonly IScadaAlarmRepository _alarms;
    private readonly IWorkOrderRepository _workOrderRepository;
    private readonly ITagRepository _tags;
    private readonly WorkOrderService _workOrders;
    private readonly ILogger<IncidentService> _logger;
    private readonly SemaphoreSlim _correlationGate = new(1, 1);

    public IncidentService(
        IIncidentRepository incidents,
        IScadaAlarmRepository alarms,
        IWorkOrderRepository workOrderRepository,
        ITagRepository tags,
        WorkOrderService workOrders,
        ILogger<IncidentService> logger)
    {
        _incidents = incidents;
        _alarms = alarms;
        _workOrderRepository = workOrderRepository;
        _tags = tags;
        _workOrders = workOrders;
        _logger = logger;
    }

    public Task<List<Incident>> ListAsync(IncidentState? state, string? assetId, CancellationToken ct = default) =>
        _incidents.GetAllAsync(state, assetId, ct);

    public Task<Incident?> GetAsync(string id, CancellationToken ct = default) =>
        _incidents.GetByIdAsync(id, ct);

    public async Task<Incident> CreateManualAsync(
        string title,
        string? description,
        string? assetId,
        IEnumerable<long>? alarmIds,
        string actor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Incident title is required.", nameof(title));
        var now = DateTimeOffset.UtcNow;
        var incident = new Incident
        {
            Title = title.Trim(),
            Description = description?.Trim() ?? string.Empty,
            AssetId = Normalize(assetId),
            CreatedAt = now,
            UpdatedAt = now,
        };
        incident.Audit.Add(new(now, NormalizeActor(actor), "created", "manual"));

        foreach (var alarmId in (alarmIds ?? []).Where(x => x > 0).Distinct())
        {
            var alarm = await _alarms.GetEventByIdAsync(alarmId, ct)
                ?? throw new InvalidOperationException($"Alarm event {alarmId} does not exist.");
            IncidentLifecycle.LinkAlarm(incident, alarmId, actor, now);
            incident.AssetId ??= Normalize(alarm.AssetIdSnapshot);
        }

        return await _incidents.CreateAsync(incident, ct);
    }

    /// <summary>
    /// Correlates a canonical alarm occurrence to one active incident. The same
    /// alarm event cannot create a second incident, and a re-armed occurrence of
    /// the same unresolved rule joins the existing active incident.
    /// </summary>
    public async Task<Incident> GetOrCreateForAlarmAsync(
        ScadaAlarmEvent alarm,
        string actor = "alarm-engine",
        CancellationToken ct = default)
    {
        if (alarm.Id <= 0) throw new ArgumentOutOfRangeException(nameof(alarm), "Persisted alarm id is required.");

        await _correlationGate.WaitAsync(ct);
        try
        {
            var existing = await _incidents.FindByAlarmAsync(alarm.Id, ct);
            if (existing is not null) return existing;

            if (!string.IsNullOrWhiteSpace(alarm.RuleId))
            {
                existing = await _incidents.FindActiveByAlarmRuleAsync(alarm.RuleId, ct);
                if (existing is not null)
                {
                    var now = DateTimeOffset.UtcNow;
                    IncidentLifecycle.LinkAlarm(existing, alarm.Id, actor, now);
                    existing.AssetId ??= Normalize(alarm.AssetIdSnapshot);
                    var linked = await _incidents.UpdateAsync(existing, ct)
                        ?? throw new InvalidOperationException($"Incident {existing.Id} disappeared while linking alarm {alarm.Id}.");
                    _logger.LogInformation("Alarm event {AlarmId} correlated to existing incident {IncidentId}.", alarm.Id, linked.Id);
                    return linked;
                }
            }

            var createdAt = DateTimeOffset.UtcNow;
            var assetId = Normalize(alarm.AssetIdSnapshot);
            if (assetId is null && !string.IsNullOrWhiteSpace(alarm.TagId))
            {
                assetId = Normalize((await _tags.GetByTagIdAsync(alarm.TagId, ct))?.AssetId);
            }
            var incident = new Incident
            {
                Title = string.IsNullOrWhiteSpace(alarm.RuleName) ? $"Alarm {alarm.Id}" : alarm.RuleName,
                Description = BuildAlarmDescription(alarm),
                AssetId = assetId,
                CreatedAt = createdAt,
                UpdatedAt = createdAt,
                AlarmIds = [alarm.Id],
            };
            incident.Audit.Add(new(createdAt, NormalizeActor(actor), "created", $"alarm:{alarm.Id}; rule:{alarm.RuleId}"));
            var created = await _incidents.CreateAsync(incident, ct);
            _logger.LogWarning("Operational incident {IncidentId} opened from alarm event {AlarmId} ({RuleId}).", created.Id, alarm.Id, alarm.RuleId);
            return created;
        }
        finally
        {
            _correlationGate.Release();
        }
    }

    /// <summary>
    /// Creates (or reuses) the alarm-generated maintenance work order and records
    /// the durable incident/work-order link. Safe to call repeatedly.
    /// </summary>
    public async Task<IncidentMaintenanceResult> EnsureMaintenanceForAlarmAsync(
        ScadaAlarmEvent alarm,
        string actor = "alarm-engine",
        CancellationToken ct = default)
    {
        var incident = await GetOrCreateForAlarmAsync(alarm, actor, ct);
        var order = await _workOrders.CreateFromAlarmAsync(alarm, ct);
        incident = await LinkWorkOrderAsync(incident, order.Id, actor, ct);
        return new IncidentMaintenanceResult { Incident = incident, WorkOrder = order };
    }

    /// <summary>Correlates an already-existing active ticket with an alarm incident.</summary>
    public async Task<IncidentMaintenanceResult> LinkExistingMaintenanceForAlarmAsync(
        ScadaAlarmEvent alarm,
        WorkOrder order,
        string actor = "alarm-engine",
        CancellationToken ct = default)
    {
        var incident = await GetOrCreateForAlarmAsync(alarm, actor, ct);
        incident = await LinkWorkOrderAsync(incident, order.Id, actor, ct);
        return new IncidentMaintenanceResult { Incident = incident, WorkOrder = order };
    }

    public async Task<IncidentMaintenanceResult?> CreateMaintenanceForIncidentAsync(
        string incidentId,
        ActorContext actor,
        CancellationToken ct = default)
    {
        var incident = await _incidents.GetByIdAsync(incidentId, ct);
        if (incident is null) return null;
        if (incident.State == IncidentState.Closed)
            throw new InvalidOperationException("Closed incident cannot create maintenance work.");

        foreach (var workOrderId in incident.WorkOrderIds)
        {
            var existing = await _workOrderRepository.GetByIdAsync(workOrderId, ct);
            if (existing is not null && !IsCompleted(existing))
                return new IncidentMaintenanceResult { Incident = incident, WorkOrder = existing };
        }

        WorkOrder order;
        var sourceAlarmId = incident.AlarmIds.LastOrDefault();
        if (sourceAlarmId > 0)
        {
            var alarm = await _alarms.GetEventByIdAsync(sourceAlarmId, ct)
                ?? throw new InvalidOperationException($"Linked alarm event {sourceAlarmId} no longer exists.");
            order = await _workOrders.CreateFromAlarmAsync(alarm, ct);
        }
        else
        {
            order = await _workOrders.CreateAsync(new WorkOrder
            {
                Title = $"[INCIDENT] {incident.Title}",
                Description = $"Maintenance work created from operational incident {incident.Id}. {incident.Description}".Trim(),
                Priority = WorkOrderPriorities.High,
            }, actor, ct);
        }

        incident = await LinkWorkOrderAsync(incident, order.Id, actor.UserId, ct);
        return new IncidentMaintenanceResult { Incident = incident, WorkOrder = order };
    }

    public async Task<Incident?> UpdateDiagnosisAsync(
        string incidentId,
        string? rootCause,
        string? resolution,
        string? downtimeCategory,
        string actor,
        CancellationToken ct = default)
    {
        var incident = await _incidents.GetByIdAsync(incidentId, ct);
        if (incident is null) return null;
        IncidentLifecycle.UpdateDiagnosis(incident, rootCause, resolution, downtimeCategory, actor, DateTimeOffset.UtcNow);
        return await _incidents.UpdateAsync(incident, ct);
    }

    public async Task<Incident?> TransitionAsync(
        string incidentId,
        IncidentState next,
        string actor,
        string? reason,
        CancellationToken ct = default)
    {
        var incident = await _incidents.GetByIdAsync(incidentId, ct);
        if (incident is null) return null;
        if (incident.State == next) return incident;

        if (next == IncidentState.Resolved)
            await VerifyResolutionEvidenceAsync(incident, ct);

        IncidentLifecycle.Transition(incident, next, actor, DateTimeOffset.UtcNow, reason);
        return await _incidents.UpdateAsync(incident, ct);
    }

    private async Task<Incident> LinkWorkOrderAsync(Incident incident, string workOrderId, string actor, CancellationToken ct)
    {
        var persisted = await _workOrderRepository.GetByIdAsync(workOrderId, ct)
            ?? throw new InvalidOperationException($"Work order {workOrderId} does not exist.");
        IncidentLifecycle.LinkWorkOrder(incident, persisted.Id, actor, DateTimeOffset.UtcNow);
        return await _incidents.UpdateAsync(incident, ct)
            ?? throw new InvalidOperationException($"Incident {incident.Id} disappeared while linking work order {workOrderId}.");
    }

    private async Task VerifyResolutionEvidenceAsync(Incident incident, CancellationToken ct)
    {
        foreach (var alarmId in incident.AlarmIds)
        {
            var alarm = await _alarms.GetEventByIdAsync(alarmId, ct)
                ?? throw new InvalidOperationException($"Cannot resolve incident: linked alarm event {alarmId} is missing.");
            if (alarm.State != AlarmStates.ClearedAck)
                throw new InvalidOperationException(
                    $"Cannot resolve incident: alarm event {alarmId} has not completed its clear/ack lifecycle (state={alarm.State}).");
        }

        foreach (var workOrderId in incident.WorkOrderIds)
        {
            var order = await _workOrderRepository.GetByIdAsync(workOrderId, ct)
                ?? throw new InvalidOperationException($"Cannot resolve incident: linked work order {workOrderId} is missing.");
            if (!IsCompleted(order))
                throw new InvalidOperationException(
                    $"Cannot resolve incident: work order {workOrderId} is still {order.Status}.");
        }
    }

    private static bool IsCompleted(WorkOrder order) =>
        string.Equals(order.Status, WorkOrderStatuses.Resolved, StringComparison.OrdinalIgnoreCase)
        || string.Equals(order.Status, WorkOrderStatuses.Closed, StringComparison.OrdinalIgnoreCase);

    private static string BuildAlarmDescription(ScadaAlarmEvent alarm)
    {
        var message = string.IsNullOrWhiteSpace(alarm.MessageSnapshot) ? alarm.RuleName : alarm.MessageSnapshot;
        return $"{message} Tag={alarm.TagId}; value={alarm.ValueAtTrigger}; threshold={alarm.ThresholdValue}; severity={alarm.Severity}.";
    }

    private static string NormalizeActor(string? actor) => string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
