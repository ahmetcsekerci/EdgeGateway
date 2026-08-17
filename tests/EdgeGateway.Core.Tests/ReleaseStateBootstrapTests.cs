using EdgeGateway.Host.Deployment;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Core.Tests;

public sealed class ReleaseStateBootstrapTests
{
    [Fact]
    public async Task Upgrade_creates_verified_pre_upgrade_backup()
    {
        using var scope = new TempScope();
        var database = Path.Combine(scope.Root, "edgegateway.db");
        CreateDatabase(database, "before-upgrade");
        var persisted = new ReleaseIdentity(1, 0, 1);
        var binary = new ReleaseIdentity(1, 1, 2);
        ReleaseStateBootstrap.RecordSuccessfulStartup(persisted, scope.Root);

        var result = ReleaseStateBootstrap.PrepareBeforeMigration(
            Configuration(database),
            binary,
            scope.Root,
            scope.Backups);

        Assert.Equal(ReleaseCompatibilityDecision.RequiresMigration, result.Decision);
        Assert.False(string.IsNullOrWhiteSpace(result.SafetyBackup));
        var safetyPath = Path.Combine(scope.Backups, result.SafetyBackup!);
        Assert.True(File.Exists(safetyPath));

        var validation = await BackupArtifactIntegrity.ValidateAsync(safetyPath);
        Assert.True(validation.IsValid, validation.Error);
        Assert.Equal(persisted, validation.Metadata?.Release);
        Assert.Equal("before-upgrade", ReadValue(safetyPath));
    }

    [Fact]
    public void Future_schema_marker_blocks_startup_before_migration()
    {
        using var scope = new TempScope();
        var database = Path.Combine(scope.Root, "edgegateway.db");
        CreateDatabase(database, "future-state");
        ReleaseStateBootstrap.RecordSuccessfulStartup(new ReleaseIdentity(1, 3, 5), scope.Root);

        var error = Assert.Throws<InvalidOperationException>(() =>
            ReleaseStateBootstrap.PrepareBeforeMigration(
                Configuration(database),
                new ReleaseIdentity(1, 2, 4),
                scope.Root,
                scope.Backups));

        Assert.Contains("newer", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(scope.Backups, "*.db"));
    }

    [Fact]
    public void Successful_startup_commits_release_identity()
    {
        using var scope = new TempScope();
        var release = new ReleaseIdentity(2, 4, 7);

        ReleaseStateBootstrap.RecordSuccessfulStartup(release, scope.Root);
        var state = ReleaseStateBootstrap.ReadState(Path.Combine(scope.Root, ReleaseStateBootstrap.StateFileName));

        Assert.Equal(release, state.Release);
        Assert.Equal(ReleaseStateBootstrap.StateFormatVersion, state.FormatVersion);
    }

    [Fact]
    public async Task Restore_queue_rejects_backup_from_future_schema()
    {
        using var scope = new TempScope();
        var backup = Path.Combine(scope.Backups, "edgegateway_future.db");
        CreateDatabase(backup, "future-backup");
        await BackupArtifactIntegrity.CreateMetadataAsync(
            backup,
            new ReleaseIdentity(
                ReleaseCatalog.Current.ProductMajor,
                ReleaseCatalog.Current.ProductMinor + 1,
                ReleaseCatalog.Current.SchemaVersion + 1));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            PendingRestoreBootstrap.QueueAsync(backup, scope.Root));

        Assert.Contains("not compatible", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(Path.Combine(scope.Root, PendingRestoreBootstrap.MarkerFileName)));
    }

    private static IConfiguration Configuration(string database) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Sqlite:ConnectionString"] = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()
            })
            .Build();

    private static void CreateDatabase(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE probe(value TEXT NOT NULL); INSERT INTO probe(value) VALUES ($value);";
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    private static string ReadValue(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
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
            Root = Path.Combine(Path.GetTempPath(), "edgegateway-release-tests", Guid.NewGuid().ToString("N"));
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
