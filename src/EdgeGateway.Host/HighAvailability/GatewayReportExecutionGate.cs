using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Reporting;

namespace EdgeGateway.Host.HighAvailability;

/// <summary>Restricts scheduled and on-demand report side effects to the HA active.</summary>
public sealed class GatewayReportExecutionGate : IReportExecutionGate
{
    private readonly IGatewayLeadership _leadership;

    public GatewayReportExecutionGate(IGatewayLeadership leadership)
    {
        _leadership = leadership;
    }

    public ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_leadership.IsReady && _leadership.IsLeader);
}
