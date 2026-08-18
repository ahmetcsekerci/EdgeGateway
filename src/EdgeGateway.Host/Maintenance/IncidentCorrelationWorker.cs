using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.HighAvailability;

namespace EdgeGateway.Host.Maintenance;

/// <summary>
/// Consumes canonical alarm lifecycle events and opens durable operational incidents.
/// Critical alarms always become incidents; rules configured for automatic maintenance
/// additionally produce/reuse a work order. The HA replication barrier fences passive
/// nodes and publishes durable state before side effects are created.
/// </summary>
public sealed class IncidentCorrelationWorker : BackgroundService
{
    private readonly IScadaAlarmRepository _alarms;
    private readonly IncidentService _incidents;
    private readonly IHaReplicationBarrier _replicationBarrier;
    private readonly ILogger<IncidentCorrelationWorker> _logger;

    public IncidentCorrelationWorker(
        IScadaAlarmRepository alarms,
        IncidentService incidents,
        IHaReplicationBarrier replicationBarrier,
        ILogger<IncidentCorrelationWorker> logger)
    {
        _alarms = alarms;
        _incidents = incidents;
        _replicationBarrier = replicationBarrier;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let schema initialization and the canonical alarm bootstrap finish first.
        await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CorrelateAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "P16 incident correlation cycle failed; canonical alarm evaluation continues independently.");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task CorrelateAsync(CancellationToken ct)
    {
        var openEvents = await _alarms.GetOpenLifecycleEventsAsync(ct);
        foreach (var alarm in openEvents.OrderBy(x => x.TriggeredAt))
        {
            var rule = string.IsNullOrWhiteSpace(alarm.RuleId)
                ? null
                : await _alarms.GetRuleByIdAsync(alarm.RuleId, ct);

            var maintenanceRequired = rule?.AutoCreateWorkOrder == true;
            var critical = string.Equals(alarm.Severity, AlarmSeverities.Critical, StringComparison.OrdinalIgnoreCase);
            if (!maintenanceRequired && !critical)
                continue;

            // Passive nodes must not create incident/work-order side effects. On the
            // active node this also gives HA a durable fence point before mutation.
            if (!await _replicationBarrier.FlushBeforeSideEffectAsync(ct))
                continue;

            if (maintenanceRequired)
            {
                var result = await _incidents.EnsureMaintenanceForAlarmAsync(alarm, ct: ct);
                _logger.LogDebug(
                    "Alarm {AlarmId} correlated to incident {IncidentId} and work order {WorkOrderId}.",
                    alarm.Id, result.Incident.Id, result.WorkOrder.Id);
            }
            else
            {
                var incident = await _incidents.GetOrCreateForAlarmAsync(alarm, ct: ct);
                _logger.LogDebug("Critical alarm {AlarmId} correlated to incident {IncidentId}.", alarm.Id, incident.Id);
            }
        }
    }
}
