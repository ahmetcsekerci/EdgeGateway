namespace EdgeGateway.Host.HighAvailability;

/// <summary>Aktif-pasif liderlik ve SQLite anlık görüntü çoğaltma seçenekleri.</summary>
public sealed class HaOptions
{
    public const string SectionName = "Ha";

    public bool Enabled { get; set; }
    public string InstanceId { get; set; } = string.Empty;
    public string CoordinationPath { get; set; } = Path.Combine(GatewayPaths.DataRoot, "ha", "coordination.db");
    public string ReplicationPath { get; set; } = Path.Combine(GatewayPaths.DataRoot, "ha", "replication");
    public int HeartbeatIntervalSeconds { get; set; } = 2;
    public int LeaseDurationSeconds { get; set; } = 10;
    public int ReplicationIntervalSeconds { get; set; } = 5;
    public bool ReplicateDatabase { get; set; } = true;
    public bool ReplicateConfiguration { get; set; } = true;
    public bool ApplyReplicaWhilePassive { get; set; } = true;

    /// <summary>
    /// Refuse takeover when database/config replication is enabled but no verified
    /// replica generation can be applied. Prevents stale-data promotion.
    /// </summary>
    public bool RequireReplicaForTakeover { get; set; } = true;
}
