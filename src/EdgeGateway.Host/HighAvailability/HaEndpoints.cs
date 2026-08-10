using EdgeGateway.Core.Abstractions;

namespace EdgeGateway.Host.HighAvailability;

public static class HaEndpoints
{
    public static void MapHaEndpoints(this WebApplication app)
    {
        app.MapGet("/api/ha/status", (IGatewayLeadership leadership) =>
            Results.Ok(new HaStatusResponse
            {
                Enabled = leadership.IsEnabled,
                Ready = leadership.IsReady,
                IsLeader = leadership.IsLeader,
                Role = leadership.IsLeader ? "Active" : "Passive",
                InstanceId = leadership.InstanceId,
                LeaderInstanceId = leadership.LeaderInstanceId,
                Epoch = leadership.Epoch,
                LeaseExpiresAtUtc = leadership.LeaseExpiresAtUtc,
                LastHeartbeatAtUtc = leadership.LastHeartbeatAtUtc,
                LastRoleChangeAtUtc = leadership.LastRoleChangeAtUtc,
                LastReplicationAtUtc = leadership.LastReplicationAtUtc,
                LastReplicatedBytes = leadership.LastReplicatedBytes,
                LastReplicationError = leadership.LastReplicationError,
            }))
            .RequireAuthorization();
    }
}

public sealed class HaStatusResponse
{
    public bool Enabled { get; set; }
    public bool Ready { get; set; }
    public bool IsLeader { get; set; }
    public string Role { get; set; } = string.Empty;
    public string InstanceId { get; set; } = string.Empty;
    public string? LeaderInstanceId { get; set; }
    public long Epoch { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public DateTimeOffset? LastHeartbeatAtUtc { get; set; }
    public DateTimeOffset? LastRoleChangeAtUtc { get; set; }
    public DateTimeOffset? LastReplicationAtUtc { get; set; }
    public long LastReplicatedBytes { get; set; }
    public string? LastReplicationError { get; set; }
}
