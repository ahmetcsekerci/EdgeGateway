using EdgeGateway.Host.Deployment;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Core.Tests;

public sealed class RecoveryOrchestratorTests
{
    [Fact]
    public async Task Staged_plan_is_bound_to_backup_hash_and_blocks_changed_artifact()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        var backup = Path.Combine(scope.Backups, "edgegateway_verified.db");
        CreateDatabase(target, "current");
        CreateDatabase(backup, "approved");
        await BackupArtifactIntegrity.CreateMetadataAsync(backup);
        var service = new RecoveryOrchestrator(Configuration(target), TimeProvider.System);

        var plan = await service.StageAsync(Path.GetFileName(backup), "planned restore", "admin");
        Assert.Equal(RecoveryPlanStates.Staged, plan.State);

        CreateDatabase(backup, "changed-after-stage", overwrite: true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteAsync(plan.PlanId));

        Assert.Contains("integrity", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.MarkerFileName)));
        Assert.Equal("current", ReadValue(target));
    }

    [Fact]
    public async Task Execute_queues_verified_restore_and_status_exposes_verified_rollback_after_startup()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        var backup = Path.Combine(scope.Backups, "edgegateway_verified.db");
        CreateDatabase(target, "current-before-restore");
        CreateDatabase(backup, "approved-backup");
        await BackupArtifactIntegrity.CreateMetadataAsync(backup);
        var configuration = Configuration(target);
        var service = new RecoveryOrchestrator(configuration, TimeProvider.System);

        var preflight = await service.PreflightAsync(Path.GetFileName(backup));
        Assert.True(preflight.Accepted, preflight.Error);
        var staged = await service.StageAsync(Path.GetFileName(backup), "recover site configuration", "admin");
        var queued = await service.ExecuteAsync(staged.PlanId);

        Assert.Equal(RecoveryPlanStates.Queued, queued.State);
        Assert.True(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.MarkerFileName)));
        var execution = PendingRestoreBootstrap.ApplyIfPending(configuration, scope.Root, scope.Backups);
        Assert.NotNull(execution);
        Assert.Equal("approved-backup", ReadValue(target));

        var status = await service.GetStatusAsync();
        Assert.Equal(RecoveryPlanStates.Completed, status.Phase);
        Assert.True(status.RollbackAvailable);
        Assert.NotNull(status.RollbackBackup);
        var rollbackPath = Path.Combine(scope.Backups, status.RollbackBackup!);
        Assert.True((await BackupArtifactIntegrity.ValidateAsync(rollbackPath)).IsValid);
        Assert.Equal("current-before-restore", ReadValue(rollbackPath));

        var rollbackPlan = await service.StageLastRollbackAsync("restore previous live state", "admin");
        Assert.Equal("RollbackLastRestore", rollbackPlan.Source);
        Assert.Equal(status.RollbackBackup, rollbackPlan.BackupFile);
        Assert.Equal(RecoveryPlanStates.Staged, rollbackPlan.State);
    }

    [Fact]
    public async Task Preflight_rejects_path_escape_and_unverified_backup()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        CreateDatabase(target, "current");
        var unverified = Path.Combine(scope.Backups, "unverified.db");
        CreateDatabase(unverified, "unsafe");
        var service = new RecoveryOrchestrator(Configuration(target), TimeProvider.System);

        var escaped = await service.PreflightAsync("../outside.db");
        var missingMetadata = await service.PreflightAsync(Path.GetFileName(unverified));

        Assert.False(escaped.Accepted);
        Assert.False(missingMetadata.Accepted);
        Assert.Contains("metadata", missingMetadata.Error!, StringComparison.OrdinalIgnoreCase);
    }

    private static IConfiguration Configuration(string target) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sqlite:ConnectionString"] = new SqliteConnectionStringBuilder
            {
                DataSource = target,
                Pooling = false,
            }.ToString(),
        }).Build();

    private static void CreateDatabase(string path, string value, bool overwrite = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (overwrite && File.Exists(path)) File.Delete(path);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS probe(value TEXT NOT NULL); DELETE FROM probe; INSERT INTO probe(value) VALUES ($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static string ReadValue(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM probe LIMIT 1;";
        return (string)command.ExecuteScalar()!;
    }

    private sealed class TempScope : IDisposable
    {
        public TempScope()
        {
            Root = Path.Combine(Path.GetTempPath(), "edgegateway-recovery-tests", Guid.NewGuid().ToString("N"));
            Backups = Path.Combine(Root, "backups");
            Directory.CreateDirectory(Backups);
        }

        public string Root { get; }
        public string Backups { get; }

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch { }
        }
    }
}
