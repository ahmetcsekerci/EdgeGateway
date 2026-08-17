using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace EdgeGateway.Host.Deployment;

public static class ReleaseCatalog
{
    // Increment ProductMajor only for an explicitly incompatible product generation.
    // Increment ProductMinor for a normal product release and SchemaVersion whenever
    // persisted SQLite state becomes forward-only.
    public static readonly ReleaseIdentity Current = new(1, 0, 1);
}

public sealed record PersistedReleaseState(
    int FormatVersion,
    ReleaseIdentity Release,
    DateTimeOffset RecordedAtUtc);

public sealed record ReleasePreparationResult(
    ReleaseCompatibilityDecision Decision,
    ReleaseIdentity? PersistedRelease,
    string? SafetyBackup,
    string Reason);

/// <summary>
/// Persists the binary/schema generation next to the database and gates startup before
/// migrations run. Version transitions automatically capture a verified pre-upgrade
/// SQLite backup. A newer schema or product-major mismatch aborts startup.
/// </summary>
public static class ReleaseStateBootstrap
{
    public const int StateFormatVersion = 1;
    public const string StateFileName = "release-state.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static ReleasePreparationResult PrepareBeforeMigration(
        IConfiguration configuration,
        ReleaseIdentity? binaryRelease = null,
        string? dataRoot = null,
        string? backupsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var current = binaryRelease ?? ReleaseCatalog.Current;
        var root = dataRoot ?? ResolveStateRoot(configuration);
        var backupDir = backupsDirectory ?? Path.Combine(root, "backups");
        var statePath = Path.Combine(root, StateFileName);

        if (!File.Exists(statePath))
        {
            return new ReleasePreparationResult(
                ReleaseCompatibilityDecision.Compatible,
                null,
                null,
                "No persisted release marker exists yet; this successful startup will establish the compatibility baseline.");
        }

        var persisted = ReadState(statePath);
        var allowDowngrade = configuration.GetValue<bool>("Deployment:AllowExplicitDowngrade");
        var compatibility = ReleaseCompatibilityPolicy.Evaluate(current, persisted.Release, allowDowngrade);
        if (!compatibility.CanStart)
            throw new InvalidOperationException($"Deployment compatibility check failed: {compatibility.Reason}");

        string? safetyBackup = null;
        if (persisted.Release != current)
        {
            var databasePath = PendingRestoreBootstrap.ResolveDatabasePath(configuration);
            if (File.Exists(databasePath))
            {
                Directory.CreateDirectory(backupDir);
                safetyBackup = Path.Combine(
                    backupDir,
                    $"edgegateway_pre_upgrade_{persisted.Release.ProductMajor}_{persisted.Release.ProductMinor}_schema_{persisted.Release.SchemaVersion}_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.db");
                CreateConsistentBackup(databasePath, safetyBackup);
                BackupArtifactIntegrity.CreateMetadataAsync(safetyBackup, persisted.Release).GetAwaiter().GetResult();
            }
        }

        return new ReleasePreparationResult(
            compatibility.Decision,
            persisted.Release,
            safetyBackup is null ? null : Path.GetFileName(safetyBackup),
            compatibility.Reason);
    }

    public static void RecordSuccessfulStartup(
        ReleaseIdentity? release = null,
        string? dataRoot = null)
    {
        var root = dataRoot ?? GatewayPaths.DataRoot;
        var state = new PersistedReleaseState(
            StateFormatVersion,
            release ?? ReleaseCatalog.Current,
            DateTimeOffset.UtcNow);
        BackupArtifactIntegrity.WriteJsonAtomicallyAsync(
            Path.Combine(root, StateFileName), state).GetAwaiter().GetResult();
    }

    public static void RecordRestoredRelease(
        ReleaseIdentity release,
        string? dataRoot = null)
    {
        RecordSuccessfulStartup(release, dataRoot);
    }

    public static string ResolveStateRoot(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var explicitDataRoot = Environment.GetEnvironmentVariable("EDGE_DATA_PATH");
        if (!string.IsNullOrWhiteSpace(explicitDataRoot))
            return Path.GetFullPath(explicitDataRoot);

        try
        {
            var databasePath = PendingRestoreBootstrap.ResolveDatabasePath(configuration);
            var directory = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrWhiteSpace(directory)) return directory;
        }
        catch (InvalidOperationException)
        {
            // Fall through to the product default when no file-backed SQLite setting
            // is available yet (for example, a composition-only architecture test).
        }

        return GatewayPaths.DataRoot;
    }

    public static PersistedReleaseState ReadState(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize<PersistedReleaseState>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("Release state is empty or invalid.");
            if (state.FormatVersion != StateFormatVersion)
                throw new InvalidDataException($"Unsupported release-state format {state.FormatVersion}.");
            return state;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Persisted release marker '{path}' is unreadable. Startup is blocked to avoid running against unknown schema state.", ex);
        }
    }

    private static void CreateConsistentBackup(string sourcePath, string destinationPath)
    {
        var sourceConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString();
        using var connection = new SqliteConnection(sourceConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"VACUUM INTO '{destinationPath.Replace("'", "''", StringComparison.Ordinal)}';";
        command.ExecuteNonQuery();
    }
}

/// <summary>
/// Hosted services start only after Program.cs has completed SQLite migrations and
/// seed work. Commit the release marker at that boundary so a failed migration never
/// claims that the new binary/schema was successfully installed.
/// </summary>
public sealed class ReleaseStateCommitService(IConfiguration configuration) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ReleaseStateBootstrap.RecordSuccessfulStartup(
            dataRoot: ReleaseStateBootstrap.ResolveStateRoot(configuration));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
