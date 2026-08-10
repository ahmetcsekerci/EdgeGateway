namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Aktif-pasif ağ geçidi rolünün işlem içindeki tek kaynağı. HA kapalıyken
/// örnek daima hazır ve liderdir; böylece çağıran servislerde özel durum gerekmez.
/// </summary>
public interface IGatewayLeadership
{
    bool IsEnabled { get; }
    bool IsReady { get; }
    bool IsLeader { get; }
    string InstanceId { get; }
    string? LeaderInstanceId { get; }
    long Epoch { get; }
    DateTimeOffset? LeaseExpiresAtUtc { get; }
    DateTimeOffset? LastHeartbeatAtUtc { get; }
    DateTimeOffset? LastRoleChangeAtUtc { get; }
    DateTimeOffset? LastReplicationAtUtc { get; }
    long LastReplicatedBytes { get; }
    string? LastReplicationError { get; }

    Task WaitUntilReadyAsync(CancellationToken ct = default);
}
