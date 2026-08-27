using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Deployment;

public sealed record BackupArtifactMetadata(
    int FormatVersion,
    string FileName,
    long SizeBytes,
    string Sha256,
    DateTimeOffset CreatedAtUtc,
    ReleaseIdentity Release);

public sealed record BackupArtifactValidation(
    bool IsValid,
    string? Error,
    BackupArtifactMetadata? Metadata);

/// <summary>
/// Produces and validates tamper-evident metadata for standalone SQLite backups.
/// Validation includes file identity, length, SHA-256, SQLite quick_check and the
/// product/schema release identity required for safe restore decisions.
/// </summary>
public static class BackupArtifactIntegrity
{
    public const int CurrentFormatVersion = 2;
    public const long MaximumMetadataBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static string MetadataPath(string backupPath) => backupPath + ".metadata.json";

    public static async Task<BackupArtifactMetadata> CreateMetadataAsync(
        string backupPath,
        ReleaseIdentity? release = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (!File.Exists(backupPath)) throw new FileNotFoundException("Backup file does not exist.", backupPath);

        await EnsureSqliteHealthyAsync(backupPath, cancellationToken);
        var info = new FileInfo(backupPath);
        var metadata = new BackupArtifactMetadata(
            CurrentFormatVersion,
            info.Name,
            info.Length,
            await ComputeSha256Async(backupPath, cancellationToken),
            DateTimeOffset.UtcNow,
            release ?? ReleaseCatalog.Current);

        await WriteJsonAtomicallyAsync(MetadataPath(backupPath), metadata, cancellationToken);
        return metadata;
    }

    public static async Task<BackupArtifactValidation> ValidateAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
            if (!File.Exists(backupPath)) return Invalid("Backup database file does not exist.");

            var metadataPath = MetadataPath(backupPath);
            if (!File.Exists(metadataPath))
                return Invalid("Backup integrity metadata is missing. Legacy/unverified backups cannot be restored automatically.");
            if (new FileInfo(metadataPath).Length > MaximumMetadataBytes)
                return Invalid($"Backup integrity metadata exceeds {MaximumMetadataBytes} bytes.");

            BackupArtifactMetadata? metadata;
            await using (var metadataStream = File.OpenRead(metadataPath))
            {
                metadata = await JsonSerializer.DeserializeAsync<BackupArtifactMetadata>(metadataStream, JsonOptions, cancellationToken);
            }

            if (metadata is null) return Invalid("Backup integrity metadata is invalid.");
            if (metadata.FormatVersion != CurrentFormatVersion)
                return Invalid($"Unsupported backup metadata format {metadata.FormatVersion}.", metadata);
            if (!string.Equals(metadata.FileName, Path.GetFileName(backupPath), StringComparison.Ordinal))
                return Invalid("Backup metadata filename does not match the database file.", metadata);
            if (metadata.Release.ProductMajor <= 0 || metadata.Release.SchemaVersion <= 0)
                return Invalid("Backup release identity is invalid.", metadata);

            var info = new FileInfo(backupPath);
            if (info.Length != metadata.SizeBytes)
                return Invalid("Backup file size does not match integrity metadata.", metadata);

            var actualHash = await ComputeSha256Async(backupPath, cancellationToken);
            if (!string.Equals(actualHash, metadata.Sha256, StringComparison.OrdinalIgnoreCase))
                return Invalid("Backup SHA-256 does not match integrity metadata.", metadata);

            await EnsureSqliteHealthyAsync(backupPath, cancellationToken);
            return new BackupArtifactValidation(true, null, metadata);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Invalid($"Backup validation failed: {ex.Message}");
        }
    }

    public static async Task<string> ComputeSha256Async(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static async Task EnsureSqliteHealthyAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        // Integrity probes deliberately bypass Microsoft.Data.Sqlite pooling. Reusing
        // a read-only pooled handle for the same file can leak read-only semantics into
        // a later maintenance/restore connection in the same process.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check;";
        var result = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken));
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SQLite quick_check returned '{result ?? "<null>"}'.");
    }

    public static async Task WriteJsonAtomicallyAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tempPath = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    private static BackupArtifactValidation Invalid(string error, BackupArtifactMetadata? metadata = null) =>
        new(false, error, metadata);
}
