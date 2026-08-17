using EdgeGateway.Host.Deployment;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Core.Tests;

public sealed class BackupRestoreHardeningTests
{
    [Fact]
    public async Task Backup_metadata_detects_tampering()
    {
        using var scope = new TempScope();
        var backup = Path.Combine(scope.Backups, "edgegateway_test.db");
        CreateDatabase(backup, "known-good");

        var metadata = await BackupArtifactIntegrity.CreateMetadataAsync(backup);
        var valid = await BackupArtifactIntegrity.ValidateAsync(backup);

        Assert.True(valid.IsValid, valid.Error);
        Assert.Equal(metadata.Sha256, valid.Metadata?.Sha256);

        await File.AppendAllTextAsync(backup, "tampered");
        var invalid = await BackupArtifactIntegrity.ValidateAsync(backup);

        Assert.False(invalid.IsValid);
        Assert.NotNull(invalid.Error);
        Assert.Contains("integrity metadata", invalid.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pending_restore_replaces_database_and_preserves_rollback_copy()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        var backup = Path.Combine(scope.Backups, "edgegateway_20260817_120000.db");
        CreateDatabase(target, "mutated-after-backup");
        CreateDatabase(backup, "approved-backup");
        await BackupArtifactIntegrity.CreateMetadataAsync(backup);
        await PendingRestoreBootstrap.QueueAsync(backup, scope.Root);

        var configuration = Configuration(target);
        var result = PendingRestoreBootstrap.ApplyIfPending(configuration, scope.Root, scope.Backups);

        Assert.NotNull(result);
        Assert.Equal("approved-backup", ReadValue(target));
        Assert.False(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.MarkerFileName)));
        Assert.True(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.ResultFileName)));
        Assert.False(string.IsNullOrWhiteSpace(result!.RollbackBackup));

        var rollback = Path.Combine(scope.Backups, result.RollbackBackup!);
        Assert.True(File.Exists(rollback));
        Assert.True((await BackupArtifactIntegrity.ValidateAsync(rollback)).IsValid);
        Assert.Equal("mutated-after-backup", ReadValue(rollback));
    }

    [Fact]
    public async Task Pending_restore_publishes_restored_database_over_newer_HA_replica()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        var backup = Path.Combine(scope.Backups, "edgegateway_20260817_121500.db");
        var replication = Path.Combine(scope.Root, "ha", "replication");
        var coordination = Path.Combine(scope.Root, "ha", "coordination.db");
        Directory.CreateDirectory(replication);

        CreateDatabase(backup, "approved-backup");
        await BackupArtifactIntegrity.CreateMetadataAsync(backup);

        // This is the exact field failure we need to prevent: the live database and
        // last HA snapshot moved forward after the backup the operator selected.
        CreateDatabase(target, "work-order-created-after-backup");
        var staleSnapshotName = "edgegateway-replica-8-42.db";
        var staleSnapshot = Path.Combine(replication, staleSnapshotName);
        File.Copy(target, staleSnapshot);
        var staleHash = await BackupArtifactIntegrity.ComputeSha256Async(staleSnapshot);
        var staleBytes = new FileInfo(staleSnapshot).Length;
        File.WriteAllText(
            Path.Combine(replication, "replication.manifest"),
            $"8|42|{DateTimeOffset.UtcNow:O}|old-primary|old-owner|{staleBytes}|{staleSnapshotName}|{staleHash}||");

        await PendingRestoreBootstrap.QueueAsync(backup, scope.Root);
        var configuration = Configuration(
            target,
            ("Ha:Enabled", "true"),
            ("Ha:ReplicateDatabase", "true"),
            ("Ha:InstanceId", "restored-primary"),
            ("Ha:ReplicationPath", replication),
            ("Ha:CoordinationPath", coordination));

        var result = PendingRestoreBootstrap.ApplyIfPending(configuration, scope.Root, scope.Backups);

        Assert.NotNull(result);
        Assert.Equal("approved-backup", ReadValue(target));

        var manifest = File.ReadAllText(Path.Combine(replication, "replication.manifest")).Split('|');
        Assert.True(long.Parse(manifest[0]) > 8);
        Assert.Equal("1", manifest[1]);
        Assert.StartsWith("operator-restore-", manifest[4], StringComparison.Ordinal);

        var authoritativeSnapshot = Path.Combine(replication, manifest[6]);
        Assert.True(File.Exists(authoritativeSnapshot));
        Assert.Equal("approved-backup", ReadValue(authoritativeSnapshot));
        Assert.Equal(await BackupArtifactIntegrity.ComputeSha256Async(authoritativeSnapshot), manifest[7]);
        Assert.False(File.Exists(staleSnapshot));
    }

    [Fact]
    public async Task Pending_restore_fails_closed_if_approved_backup_changes()
    {
        using var scope = new TempScope();
        var target = Path.Combine(scope.Root, "edgegateway.db");
        var backup = Path.Combine(scope.Backups, "edgegateway_20260817_130000.db");
        CreateDatabase(target, "current");
        CreateDatabase(backup, "approved");
        await BackupArtifactIntegrity.CreateMetadataAsync(backup);
        await PendingRestoreBootstrap.QueueAsync(backup, scope.Root);

        CreateDatabase(backup, "replaced-after-approval", overwrite: true);

        var error = Assert.Throws<InvalidOperationException>(() =>
            PendingRestoreBootstrap.ApplyIfPending(Configuration(target), scope.Root, scope.Backups));

        Assert.Contains("integrity", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("current", ReadValue(target));
        Assert.True(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.MarkerFileName)));
    }

    private static IConfiguration Configuration(
        string target,
        params (string Key, string? Value)[] additional)
    {
        var values = new Dictionary<string, string?>
        {
            ["Sqlite:ConnectionString"] = new SqliteConnectionStringBuilder { DataSource = target }.ToString()
        };
        foreach (var (key, value) in additional) values[key] = value;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static void CreateDatabase(string path, string value, bool overwrite = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (overwrite && File.Exists(path)) File.Delete(path);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS probe(value TEXT NOT NULL); DELETE FROM probe; INSERT INTO probe(value) VALUES ($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static string ReadValue(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM probe LIMIT 1;";
        return (string)command.ExecuteScalar()!;
    }

    private sealed class TempScope : IDisposable
    {
        public TempScope()
        {
            Root = Path.Combine(Path.GetTempPath(), "edgegateway-backup-tests", Guid.NewGuid().ToString("N"));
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
