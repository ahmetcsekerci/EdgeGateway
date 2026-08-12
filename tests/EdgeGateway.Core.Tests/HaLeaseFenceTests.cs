using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.HighAvailability;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class HaLeaseFenceTests
{
    [Fact]
    public async Task MatchingDistributedLease_AllowsWriteFence()
    {
        var path = await CreateLeaseAsync("gateway-a", epoch: 7, DateTimeOffset.UtcNow.AddMinutes(1));
        try
        {
            var leadership = new StubLeadership("gateway-a", epoch: 7, isLeader: true);
            var decision = await HaLeaseFence.ValidateAsync(
                leadership,
                new HaOptions { Enabled = true, CoordinationPath = path });

            Assert.True(decision.IsValid);
            Assert.Equal(7, decision.Epoch);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public async Task NewerDistributedEpoch_FencesStaleLeaderImmediately()
    {
        var path = await CreateLeaseAsync("gateway-b", epoch: 12, DateTimeOffset.UtcNow.AddMinutes(1));
        try
        {
            // The process can still have a locally cached active role/old epoch.
            var stale = new StubLeadership("gateway-a", epoch: 11, isLeader: true);
            var decision = await HaLeaseFence.ValidateAsync(
                stale,
                new HaOptions { Enabled = true, CoordinationPath = path });

            Assert.False(decision.IsValid);
            Assert.Equal("distributed-leader-changed", decision.Reason);
            Assert.Equal(12, decision.Epoch);
            Assert.Equal("gateway-b", decision.LeaderInstanceId);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public async Task CoordinatorUnavailable_FailsClosed()
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-ha-fence", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "missing", "coordination.db");
        var stale = new StubLeadership("gateway-a", epoch: 3, isLeader: true);

        var decision = await HaLeaseFence.ValidateAsync(
            stale,
            new HaOptions { Enabled = true, CoordinationPath = path });

        Assert.False(decision.IsValid);
        Assert.Equal("distributed-fence-unavailable", decision.Reason);
    }

    [Fact]
    public async Task ExpiredDistributedLease_FailsClosed()
    {
        var path = await CreateLeaseAsync("gateway-a", epoch: 4, DateTimeOffset.UtcNow.AddSeconds(-1));
        try
        {
            var leadership = new StubLeadership("gateway-a", epoch: 4, isLeader: true);
            var decision = await HaLeaseFence.ValidateAsync(
                leadership,
                new HaOptions { Enabled = true, CoordinationPath = path });

            Assert.False(decision.IsValid);
            Assert.Equal("distributed-lease-expired", decision.Reason);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    private static async Task<string> CreateLeaseAsync(string leader, long epoch, DateTimeOffset expires)
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-ha-fence", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "coordination.db");

        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE ha_leases (
                lease_name TEXT PRIMARY KEY,
                leader_instance_id TEXT NOT NULL,
                owner_token TEXT NOT NULL DEFAULT '',
                lease_expires_at_utc TEXT NOT NULL,
                epoch INTEGER NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            INSERT INTO ha_leases
                (lease_name, leader_instance_id, owner_token, lease_expires_at_utc, epoch, updated_at_utc)
            VALUES ('gateway-active', @Leader, 'test-owner', @Expires, @Epoch, @Now);
            """;
        command.Parameters.AddWithValue("@Leader", leader);
        command.Parameters.AddWithValue("@Expires", expires.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@Epoch", epoch);
        command.Parameters.AddWithValue("@Now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync();
        return path;
    }

    private sealed class StubLeadership : IGatewayLeadership
    {
        public StubLeadership(string instanceId, long epoch, bool isLeader)
        {
            InstanceId = instanceId;
            Epoch = epoch;
            IsLeader = isLeader;
            LeaderInstanceId = isLeader ? instanceId : null;
        }

        public bool IsEnabled => true;
        public bool IsReady => true;
        public bool IsLeader { get; }
        public string InstanceId { get; }
        public string? LeaderInstanceId { get; }
        public long Epoch { get; }
        public DateTimeOffset? LeaseExpiresAtUtc => DateTimeOffset.UtcNow.AddMinutes(1);
        public DateTimeOffset? LastHeartbeatAtUtc => DateTimeOffset.UtcNow;
        public DateTimeOffset? LastRoleChangeAtUtc => DateTimeOffset.UtcNow;
        public DateTimeOffset? LastReplicationAtUtc => null;
        public long LastReplicatedBytes => 0;
        public string? LastReplicationError => null;
        public Task WaitUntilReadyAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
