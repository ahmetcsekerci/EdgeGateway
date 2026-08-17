using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Host.Deployment;

public sealed record PendingRestoreRequest(
    string FileName,
    string Sha256,
    DateTimeOffset RequestedAtUtc);

public sealed record RestoreExecutionResult(
    string RestoredBackup,
    string? RollbackBackup,
    string Sha256,
    DateTimeOffset RestoredAtUtc);

/// <summary>
/// Queues and executes a database restore while the gateway database is still closed.
/// The marker contains only a verified backup identity, never an arbitrary path.
/// </summary>
public static class PendingRestoreBootstrap
{
    public const string MarkerFileName = ".restore_marker.json";
    public const string ResultFileName = ".restore_result.json";

    public static async Task<PendingRestoreRequest> QueueAsync(
        string backupPath,
        string? dataRoot = null,
        CancellationToken cancellationToken = default)
    {
        var validation = await BackupArtifactIntegrity.ValidateAsync(backupPath, cancellationToken);
        if (!validation.IsValid || validation.Metadata is null)
            throw new InvalidDataException(validation.Error ?? "Backup is not restorable.");

        EnsureReleaseCanBeRestored(validation.Metadata.Release);

        var root = dataRoot ?? GatewayPaths.DataRoot;
        var request = new PendingRestoreRequest(
            Path.GetFileName(backupPath),
            validation.Metadata.Sha256,
            DateTimeOffset.UtcNow);

        await BackupArtifactIntegrity.WriteJsonAtomicallyAsync(
            Path.Combine(root, MarkerFileName), request, cancellationToken);
        return request;
    }

    /// <summary>
    /// Runs synchronously during host composition, before SqliteConnectionFactory or
    /// migration services can open the database. If verification fails, startup fails
    /// closed and the marker remains for operator inspection.
    /// </summary>
    public static RestoreExecutionResult? ApplyIfPending(
        IConfiguration configuration,
        string? dataRoot = null,
        string? backupsDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var root = dataRoot ?? GatewayPaths.DataRoot;
        var backupDir = backupsDirectory ?? GatewayPaths.BackupsDirectory;
        var markerPath = Path.Combine(root, MarkerFileName);
        if (!File.Exists(markerPath)) return null;

        PendingRestoreRequest request;
        try
        {
            request = JsonSerializer.Deserialize<PendingRestoreRequest>(File.ReadAllText(markerPath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("Restore marker is empty or invalid.");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Pending restore marker '{markerPath}' cannot be read. Remove or repair it before restarting the gateway.", ex);
        }

        ValidateBackupFileName(request.FileName);
        var backupPath = Path.GetFullPath(Path.Combine(backupDir, request.FileName));
        EnsureUnderDirectory(backupPath, backupDir);

        var validation = BackupArtifactIntegrity.ValidateAsync(backupPath).GetAwaiter().GetResult();
        if (!validation.IsValid || validation.Metadata is null)
            throw new InvalidOperationException(
                $"Pending restore '{request.FileName}' failed integrity validation: {validation.Error}");
        if (!string.Equals(validation.Metadata.Sha256, request.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Pending restore '{request.FileName}' no longer matches the backup that was approved for restore.");

        EnsureReleaseCanBeRestored(validation.Metadata.Release);

        var targetPath = ResolveDatabasePath(configuration);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        Directory.CreateDirectory(backupDir);

        string? rollbackBackup = null;
        if (File.Exists(targetPath))
        {
            rollbackBackup = Path.Combine(
                backupDir,
                $"edgegateway_pre_restore_{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}.db");
            CreateConsistentCopy(targetPath, rollbackBackup);
            BackupArtifactIntegrity.CreateMetadataAsync(rollbackBackup).GetAwaiter().GetResult();
        }

        var restoreTemp = targetPath + ".restore.tmp";
        try
        {
            File.Copy(backupPath, restoreTemp, overwrite: true);
            var tempHash = BackupArtifactIntegrity.ComputeSha256Async(restoreTemp).GetAwaiter().GetResult();
            if (!string.Equals(tempHash, request.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Restore staging copy failed SHA-256 verification.");
            BackupArtifactIntegrity.EnsureSqliteHealthyAsync(restoreTemp).GetAwaiter().GetResult();

            DeleteIfExists(targetPath + "-wal");
            DeleteIfExists(targetPath + "-shm");
            File.Move(restoreTemp, targetPath, overwrite: true);

            // A restart under HA can initially be passive until the old lease token
            // expires. Publish the restored DB as a newer authoritative HA replica
            // before the leadership service starts, otherwise its passive recovery
            // path can overwrite this operator restore with the pre-restore snapshot.
            var haPublication = HaRestoreReplicaBootstrap.PublishIfEnabled(configuration, targetPath);

            // The next pre-migration compatibility check must reason about the
            // release/schema that actually produced the restored database, not the
            // binary that happened to queue the restore.
            ReleaseStateBootstrap.RecordRestoredRelease(validation.Metadata.Release, root);

            var result = new RestoreExecutionResult(
                request.FileName,
                rollbackBackup is null ? null : Path.GetFileName(rollbackBackup),
                request.Sha256,
                DateTimeOffset.UtcNow);
            BackupArtifactIntegrity.WriteJsonAtomicallyAsync(
                Path.Combine(root, ResultFileName), result).GetAwaiter().GetResult();

            File.Delete(markerPath);
            Console.Error.WriteLine(
                $"[EdgeGateway] Verified database restore applied from '{request.FileName}'. " +
                (rollbackBackup is null ? "No prior database existed." : $"Rollback backup: '{Path.GetFileName(rollbackBackup)}'.") +
                (haPublication is null ? string.Empty :
                    $" HA restore replica: '{haPublication.SnapshotName}' (epoch {haPublication.Epoch})."));
            return result;
        }
        catch
        {
            DeleteIfExists(restoreTemp);
            throw;
        }
    }

    public static string ResolveDatabasePath(IConfiguration configuration)
    {
        var connectionString = configuration["Sqlite:ConnectionString"];
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Sqlite:ConnectionString is required to execute a restore.");

        var builder = new SqliteConnectionStringBuilder(connectionString);
        var dataSource = builder.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource)
            || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
            || dataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Database restore requires a file-backed SQLite data source.");

        return Path.GetFullPath(dataSource);
    }

    private static void EnsureReleaseCanBeRestored(ReleaseIdentity backupRelease)
    {
        var compatibility = ReleaseCompatibilityPolicy.Evaluate(
            ReleaseCatalog.Current,
            backupRelease,
            allowExplicitDowngrade: false);
        if (!compatibility.CanStart)
            throw new InvalidDataException(
                $"Backup release {backupRelease.ProductMajor}.{backupRelease.ProductMinor}/schema {backupRelease.SchemaVersion} " +
                $"is not compatible with this gateway binary: {compatibility.Reason}");
    }

    private static void CreateConsistentCopy(string sourcePath, string destinationPath)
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

    private static void ValidateBackupFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains("..", StringComparison.Ordinal)
            || fileName.Contains('/', StringComparison.Ordinal)
            || fileName.Contains('\\', StringComparison.Ordinal)
            || Path.IsPathRooted(fileName)
            || !string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)
            || !fileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Restore marker contains an invalid backup file name.");
    }

    private static void EnsureUnderDirectory(string filePath, string directory)
    {
        var root = Path.GetFullPath(directory + Path.DirectorySeparatorChar);
        if (!filePath.StartsWith(root, StringComparison.Ordinal))
            throw new InvalidDataException("Restore backup resolved outside the backup directory.");
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
