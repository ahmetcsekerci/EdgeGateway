using EdgeGateway.Core.Models;
using EdgeGateway.Host.Migration;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class P20MigrationPersistenceTests
{
    [Fact]
    public async Task Project_mapping_and_latest_reference_survive_repository_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"migration-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={path}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        try
        {
            await new SqliteMigrator(factory).MigrateAsync();
            var schema = new MigrationSchemaHostedService(factory, NullLogger<MigrationSchemaHostedService>.Instance);
            await schema.StartAsync(default);
            await schema.StartAsync(default);

            var repo = new SqliteMigrationRepository(factory);
            var project = await repo.CreateProjectAsync(new MigrationProject
            {
                Name = "Legacy SCADA replacement",
                SourceSystem = "Legacy SCADA",
                State = MigrationProjectState.Shadow
            });
            await repo.ReplaceMappingsAsync(project.Id,
            [
                new ShadowTagMapping { ProjectId = project.Id, LegacyTag = "OLD.PV", EdgeTagId = "NEW_PV", MaxAgeSeconds = 10 }
            ]);

            var latest = DateTimeOffset.UtcNow;
            await repo.UpsertReferenceSamplesAsync(project.Id,
            [
                new ShadowReferenceSample { ProjectId = project.Id, LegacyTag = "OLD.PV", Value = 42, Timestamp = latest, Quality = "Good" }
            ]);
            // Out-of-order collector delivery must not rewind the validation baseline.
            await repo.UpsertReferenceSamplesAsync(project.Id,
            [
                new ShadowReferenceSample { ProjectId = project.Id, LegacyTag = "OLD.PV", Value = 999, Timestamp = latest.AddMinutes(-1), Quality = "Good" }
            ]);

            var restarted = new SqliteMigrationRepository(factory);
            var loaded = await restarted.GetProjectAsync(project.Id);
            var mappings = await restarted.GetMappingsAsync(project.Id);
            var references = await restarted.GetLatestReferenceSamplesAsync(project.Id);

            Assert.Equal(MigrationProjectState.Shadow, loaded?.State);
            Assert.Single(mappings);
            Assert.Equal("NEW_PV", mappings[0].EdgeTagId);
            Assert.Equal(42, references["OLD.PV"].Value);
            Assert.Equal(latest, references["OLD.PV"].Timestamp);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }
}
