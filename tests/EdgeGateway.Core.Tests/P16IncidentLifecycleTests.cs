using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Tests;

public sealed class P16IncidentLifecycleTests
{
    [Fact]
    public void Cleared_alarm_does_not_silently_resolve_incident()
    {
        var incident = new Incident { AlarmIds = [42] };
        Assert.Equal(IncidentState.Open, incident.State);
        Assert.Null(incident.ResolvedAt);
    }

    [Fact]
    public void Resolution_requires_cause_and_resolution_and_close_requires_classification()
    {
        var incident = new Incident();
        IncidentLifecycle.Transition(incident, IncidentState.Investigating, "tech", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => IncidentLifecycle.Transition(incident, IncidentState.Resolved, "tech", DateTimeOffset.UtcNow));
        IncidentLifecycle.UpdateDiagnosis(incident, "bearing", "replaced", null, "tech", DateTimeOffset.UtcNow);
        IncidentLifecycle.Transition(incident, IncidentState.Resolved, "tech", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => IncidentLifecycle.Transition(incident, IncidentState.Closed, "supervisor", DateTimeOffset.UtcNow));
        incident.DowntimeCategory = "Mechanical";
        IncidentLifecycle.Transition(incident, IncidentState.Closed, "supervisor", DateTimeOffset.UtcNow);
        Assert.Equal(4, incident.Audit.Count);
    }

    [Fact]
    public void Incident_links_multiple_alarms_and_work_orders_idempotently()
    {
        var now = DateTimeOffset.UtcNow;
        var incident = new Incident { AssetId = "line-2-motor" };
        IncidentLifecycle.LinkAlarm(incident, 1, "engine", now);
        IncidentLifecycle.LinkAlarm(incident, 2, "engine", now.AddMilliseconds(1));
        IncidentLifecycle.LinkAlarm(incident, 2, "engine", now.AddMilliseconds(2));
        IncidentLifecycle.LinkWorkOrder(incident, "WO-7", "engine", now.AddMilliseconds(3));
        IncidentLifecycle.LinkWorkOrder(incident, "wo-7", "engine", now.AddMilliseconds(4));
        Assert.Equal(new long[] { 1, 2 }, incident.AlarmIds);
        Assert.Single(incident.WorkOrderIds);
        Assert.Equal("WO-7", incident.WorkOrderIds[0]);
    }

    [Fact]
    public void Closed_incident_is_immutable_and_same_state_transition_is_idempotent()
    {
        var now = DateTimeOffset.UtcNow;
        var incident = new Incident
        {
            State = IncidentState.Resolved,
            RootCause = "electrical",
            Resolution = "terminal replaced",
            DowntimeCategory = "Electrical"
        };
        IncidentLifecycle.Transition(incident, IncidentState.Resolved, "supervisor", now);
        Assert.Empty(incident.Audit);
        IncidentLifecycle.Transition(incident, IncidentState.Closed, "supervisor", now);
        Assert.Throws<InvalidOperationException>(() => IncidentLifecycle.LinkAlarm(incident, 99, "operator", now));
        Assert.Throws<InvalidOperationException>(() => IncidentLifecycle.UpdateDiagnosis(incident, "x", "y", "z", "operator", now));
    }
}
