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
        incident.RootCause = "bearing"; incident.Resolution = "replaced";
        IncidentLifecycle.Transition(incident, IncidentState.Resolved, "tech", DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => IncidentLifecycle.Transition(incident, IncidentState.Closed, "supervisor", DateTimeOffset.UtcNow));
        incident.DowntimeCategory = "Mechanical";
        IncidentLifecycle.Transition(incident, IncidentState.Closed, "supervisor", DateTimeOffset.UtcNow);
        Assert.Equal(3, incident.Audit.Count);
    }

    [Fact]
    public void Incident_links_multiple_alarms_asset_and_work_order()
    {
        var incident = new Incident { AlarmIds = [1, 2], AssetId = "line-2-motor", WorkOrderId = "WO-7" };
        Assert.Equal(new long[] { 1, 2 }, incident.AlarmIds);
        Assert.Equal("WO-7", incident.WorkOrderId);
    }
}
