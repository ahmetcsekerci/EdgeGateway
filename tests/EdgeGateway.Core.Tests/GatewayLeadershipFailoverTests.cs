using EdgeGateway.Host.Config;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class GatewayLeadershipFailoverTests
{
    [Fact]
    public async Task ReplicaRotation_DoesNotKeepDeletedSnapshotsOpen()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-ha", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var coordination = Path.Combine(directory, "shared", "coordination.db");
        var replication = Path.Combine(directory, "shared", "replication");
        var service = CreateService(
            "gateway-rotation",
            Path.Combine(directory, "gateway.db"),
            coordination,
            replication,
            replicateDatabase: true);

        try
        {
            await service.StartAsync(CancellationToken.None);
            await service.WaitUntilReadyAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(
                () => ReadReplicaGeneration(replication) >= 6,
                TimeSpan.FromSeconds(12));

            var leakedSnapshots = Directory.EnumerateFileSystemEntries("/proc/self/fd")
                .Select(path => new FileInfo(path).LinkTarget)
                .Where(target => target is not null
                    && target.Contains(replication, StringComparison.Ordinal)
                    && target.EndsWith(" (deleted)", StringComparison.Ordinal))
                .ToList();

            Assert.Empty(leakedSnapshots);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Takeover_FromPreviousSchemaReplica_RunsMigrationsBeforeLeadership()
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-ha", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var coordination = Path.Combine(directory, "shared", "coordination.db");
        var replication = Path.Combine(directory, "shared", "replication");
        var publisherDatabase = Path.Combine(directory, "publisher.db");
        var standbyDatabase = Path.Combine(directory, "standby.db");

        await CreatePreviousVersionDatabaseAsync(publisherDatabase);
        var publisher = CreateService(
            "gateway-old",
            publisherDatabase,
            coordination,
            replication,
            replicateDatabase: true,
            requireReplicaForTakeover: false);
        var standbyFactory = CreateFactory(standbyDatabase);
        await new SqliteMigrator(standbyFactory).MigrateAsync();
        var standbyReporting = new ReportingRepository(
            standbyFactory,
            NullLogger<ReportingRepository>.Instance);
        await standbyReporting.InitializeAsync();
        var standby = CreateServiceCore(
            "gateway-upgraded",
            standbyFactory,
            coordination,
            replication,
            replicateDatabase: true,
            requireReplicaForTakeover: true,
            standbyReporting);
        var publisherStopped = false;

        try
        {
            await publisher.StartAsync(CancellationToken.None);
            await publisher.WaitUntilReadyAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(
                () => File.Exists(Path.Combine(replication, "replication.manifest")),
                TimeSpan.FromSeconds(5));

            await publisher.StopAsync(CancellationToken.None);
            publisherStopped = true;

            await standby.StartAsync(CancellationToken.None);
            await standby.WaitUntilReadyAsync().WaitAsync(TimeSpan.FromSeconds(8));
            await WaitUntilAsync(() => standby.IsLeader, TimeSpan.FromSeconds(8));

            await using var connection = standbyFactory.CreateConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('alarm_rules') WHERE name = 'suppressed_by';";
            Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);

            command.CommandText = """
                SELECT COUNT(*)
                FROM sqlite_master
                WHERE type = 'table'
                  AND name IN ('report_schedules', 'report_generation_logs');
                """;
            Assert.Equal(2L, (long)(await command.ExecuteScalarAsync())!);

            var repository = new SqliteScadaAlarmRepository(standbyFactory);
            var rules = await repository.GetEnabledRulesAsync(CancellationToken.None);
            Assert.Empty(rules);
        }
        finally
        {
            if (!publisherStopped)
            {
                await publisher.StopAsync(CancellationToken.None);
            }
            await standby.StopAsync(CancellationToken.None);
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExpiredActiveHeartbeat_PromotesStandbyForAlarmProcessing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-ha", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var coordination = Path.Combine(directory, "shared", "coordination.db");
        var replication = Path.Combine(directory, "shared", "replication");
        var first = CreateService("gateway-a", Path.Combine(directory, "a.db"), coordination, replication);
        var second = CreateService("gateway-b", Path.Combine(directory, "b.db"), coordination, replication);
        var firstStopped = false;

        try
        {
            await first.StartAsync(CancellationToken.None);
            await first.WaitUntilReadyAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await second.StartAsync(CancellationToken.None);
            await second.WaitUntilReadyAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await WaitUntilAsync(() => first.IsLeader ^ second.IsLeader, TimeSpan.FromSeconds(5));

            var active = first.IsLeader ? first : second;
            var standby = ReferenceEquals(active, first) ? second : first;
            var initialEpoch = active.Epoch;

            await active.StopAsync(CancellationToken.None);
            firstStopped = ReferenceEquals(active, first);
            await WaitUntilAsync(() => standby.IsLeader, TimeSpan.FromSeconds(8));

            Assert.True(standby.IsReady);
            Assert.True(standby.IsLeader);
            Assert.Equal(standby.InstanceId, standby.LeaderInstanceId);
            Assert.True(standby.Epoch > initialEpoch);
        }
        finally
        {
            if (!firstStopped)
            {
                await first.StopAsync(CancellationToken.None);
            }
            await second.StopAsync(CancellationToken.None);
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static GatewayLeadershipService CreateService(
        string instanceId,
        string databasePath,
        string coordinationPath,
        string replicationPath,
        bool replicateDatabase = false,
        bool requireReplicaForTakeover = false)
    {
        var factory = CreateFactory(databasePath);
        var reportingRepository = new ReportingRepository(
            factory,
            NullLogger<ReportingRepository>.Instance);
        return CreateServiceCore(
            instanceId,
            factory,
            coordinationPath,
            replicationPath,
            replicateDatabase,
            requireReplicaForTakeover,
            reportingRepository);
    }

    private static GatewayLeadershipService CreateServiceCore(
        string instanceId,
        SqliteConnectionFactory factory,
        string coordinationPath,
        string replicationPath,
        bool replicateDatabase,
        bool requireReplicaForTakeover,
        ReportingRepository reportingRepository)
    {
        return new GatewayLeadershipService(
            Options.Create(new HaOptions
            {
                Enabled = true,
                InstanceId = instanceId,
                CoordinationPath = coordinationPath,
                ReplicationPath = replicationPath,
                HeartbeatIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                ReplicationIntervalSeconds = 1,
                ReplicateDatabase = replicateDatabase,
                ReplicateConfiguration = false,
                ApplyReplicaWhilePassive = true,
                RequireReplicaForTakeover = requireReplicaForTakeover,
            }),
            factory,
            new SqliteMigrator(factory),
            reportingRepository,
            new RuntimeConfig(),
            NullLogger<GatewayLeadershipService>.Instance);
    }

    private static SqliteConnectionFactory CreateFactory(string databasePath) =>
        new(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={databasePath}" }),
            NullLogger<SqliteConnectionFactory>.Instance);

    private static async Task CreatePreviousVersionDatabaseAsync(string databasePath)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE alarm_rules (
                id TEXT PRIMARY KEY,
                tag_id TEXT NOT NULL,
                name TEXT NOT NULL DEFAULT '',
                severity TEXT NOT NULL DEFAULT 'Warning',
                alarm_type TEXT NOT NULL DEFAULT 'High',
                threshold_value REAL NOT NULL DEFAULT 0,
                deadband REAL NOT NULL DEFAULT 0,
                is_enabled INTEGER NOT NULL DEFAULT 1,
                notify_email INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (!predicate())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("The expected HA role transition did not occur.");
            }
            await Task.Delay(100);
        }
    }

    private static long ReadReplicaGeneration(string replicationPath)
    {
        try
        {
            var manifest = File.ReadAllText(Path.Combine(replicationPath, "replication.manifest"));
            var parts = manifest.Split('|');
            return parts.Length > 1 && long.TryParse(parts[1], out var generation) ? generation : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}
