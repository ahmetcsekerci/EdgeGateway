using System.Reflection;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P0CorrectnessTests
{
    [Fact]
    public async Task NoOpSyncTarget_NeverAcknowledgesDelivery()
    {
        var target = new NoOpSyncTarget(NullLogger<NoOpSyncTarget>.Instance);
        var result = await target.PushAsync([
            new SensorRecord { Id = 1, TagId = "T1", Timestamp = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow }
        ]);

        Assert.False(result.Success);
        Assert.Contains("not configured", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SyncStatusRepository_UpgradesLegacySchema_AndPersistsDurableIdCursor()
    {
        var fixture = CreateDatabase();
        try
        {
            await using (var connection = fixture.Factory.CreateConnection())
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    CREATE TABLE SyncStatus (
                        TableName TEXT NOT NULL PRIMARY KEY,
                        LastAcknowledgedTimestamp TEXT NULL,
                        LastSyncAttempt TEXT NULL,
                        LastSyncSuccess INTEGER NOT NULL DEFAULT 0
                    );
                    """;
                await command.ExecuteNonQueryAsync();
            }

            var repository = new SqliteSyncStatusRepository(fixture.Factory);
            await repository.UpsertAsync(new SyncStatusRecord
            {
                TableName = "SensorData",
                LastAcknowledgedId = 42,
                LastAcknowledgedTimestamp = DateTimeOffset.UtcNow,
                LastSyncAttempt = DateTimeOffset.UtcNow,
                LastSyncSuccess = true,
                LastError = null,
                RetryState = "Idle",
            });

            var stored = await repository.GetAsync("SensorData");
            Assert.NotNull(stored);
            Assert.Equal(42, stored!.LastAcknowledgedId);
            Assert.True(stored.LastSyncSuccess);
            Assert.Null(stored.LastError);
            Assert.Equal("Idle", stored.RetryState);

            await using var verify = fixture.Factory.CreateConnection();
            await using var pragma = verify.CreateCommand();
            pragma.CommandText = "SELECT COUNT(*) FROM pragma_table_info('SyncStatus') WHERE name = 'LastAcknowledgedId';";
            Assert.Equal(1L, (long)(await pragma.ExecuteScalarAsync())!);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task DataSyncWorker_UsesRowIdCursor_SoEqualOrOlderTimestampsAreNotSkipped()
    {
        var fixture = CreateDatabase();
        try
        {
            await new SqliteMigrator(fixture.Factory).MigrateAsync();
            var timestamp = DateTimeOffset.UtcNow;
            await InsertSensorAsync(fixture.Factory, "T1", timestamp, 1);
            await InsertSensorAsync(fixture.Factory, "T2", timestamp, 2);

            var target = new RecordingSyncTarget();
            var statusRepository = new SqliteSyncStatusRepository(fixture.Factory);
            var syncOptions = Options.Create(new SyncOptions { Enabled = true, Target = "https://collector.example/ingest" });
            var worker = new DataSyncWorker(
                target,
                statusRepository,
                fixture.Factory,
                Substitute.For<IRetentionEngine>(),
                Substitute.For<IDiskMonitor>(),
                Substitute.For<IGatewayLeadership>(),
                syncOptions,
                NullLogger<DataSyncWorker>.Instance);

            await InvokeSyncBatchAsync(worker);
            Assert.Equal([1L, 2L], target.Batches.Single().Select(x => x.Id!.Value).ToArray());
            Assert.Equal(2, (await statusRepository.GetAsync("SensorData"))!.LastAcknowledgedId);

            // A late historian row may have the same or even an older source timestamp.
            // The durable DB row ID must still cause it to be replicated.
            await InsertSensorAsync(fixture.Factory, "T3", timestamp.AddMinutes(-5), 3);
            await InvokeSyncBatchAsync(worker);

            Assert.Equal(2, target.Batches.Count);
            Assert.Equal([3L], target.Batches[1].Select(x => x.Id!.Value).ToArray());
            Assert.Equal(3, (await statusRepository.GetAsync("SensorData"))!.LastAcknowledgedId);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    [Fact]
    public async Task SyncHealth_PersistsRetryState_AndRedactsTargetCredentials()
    {
        var fixture = CreateDatabase();
        try
        {
            await new SqliteMigrator(fixture.Factory).MigrateAsync();
            var repository = new SqliteSyncStatusRepository(fixture.Factory);
            await repository.UpsertAsync(new SyncStatusRecord
            {
                TableName = "SensorData",
                LastSyncAttempt = DateTimeOffset.UtcNow,
                LastSyncSuccess = false,
                LastError = "upstream unavailable",
                RetryState = "RetryPending",
            });

            var options = Options.Create(new SyncOptions
            {
                Enabled = true,
                Target = "https://operator:password@collector.example/ingest?token=secret#private",
            });
            var restartedHealthService = new SyncHealthService(options, repository, fixture.Factory);

            var snapshot = await restartedHealthService.GetAsync(CancellationToken.None);

            Assert.Equal("https://collector.example/ingest", snapshot.Target);
            Assert.Equal("upstream unavailable", snapshot.LastError);
            Assert.Equal("RetryPending", snapshot.RetryState);
            Assert.DoesNotContain("password", snapshot.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secret", snapshot.Target, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            fixture.Dispose();
        }
    }

    private static async Task InvokeSyncBatchAsync(DataSyncWorker worker)
    {
        var method = typeof(DataSyncWorker).GetMethod("SyncBatchAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotNull(method);
        var task = Assert.IsAssignableFrom<Task>(method!.Invoke(worker, [CancellationToken.None]));
        await task;
    }

    private static async Task InsertSensorAsync(ISqliteConnectionFactory factory, string tagId, DateTimeOffset timestamp, double value)
    {
        await using var connection = factory.CreateConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SensorData (TagId, Timestamp, Value, Quality, CreatedAt)
            VALUES (@TagId, @Timestamp, @Value, @Quality, @CreatedAt);
            """;
        command.Parameters.AddWithValue("@TagId", tagId);
        command.Parameters.AddWithValue("@Timestamp", timestamp.ToString("O"));
        command.Parameters.AddWithValue("@Value", value);
        command.Parameters.AddWithValue("@Quality", (int)Quality.Good);
        command.Parameters.AddWithValue("@CreatedAt", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private static DatabaseFixture CreateDatabase()
    {
        var directory = Path.Combine(Path.GetTempPath(), "edgegateway-p0", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={Path.Combine(directory, "p0.db")}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        return new DatabaseFixture(directory, factory);
    }

    private sealed class RecordingSyncTarget : ISyncTarget
    {
        public List<IReadOnlyList<SensorRecord>> Batches { get; } = [];

        public Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default)
        {
            Batches.Add(records.Select(r => new SensorRecord
            {
                Id = r.Id,
                TagId = r.TagId,
                Timestamp = r.Timestamp,
                Value = r.Value,
                Quality = r.Quality,
                CreatedAt = r.CreatedAt,
            }).ToList());
            return Task.FromResult(SyncResult.Ok());
        }
    }

    private sealed class DatabaseFixture(string directory, SqliteConnectionFactory factory) : IDisposable
    {
        public SqliteConnectionFactory Factory { get; } = factory;

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
