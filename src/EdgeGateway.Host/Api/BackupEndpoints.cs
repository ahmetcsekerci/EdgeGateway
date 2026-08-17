using EdgeGateway.Host.Deployment;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Database Backup & Restore admin endpoints.
/// Uses SQLite's VACUUM INTO command for consistent hot-backups, emits tamper-evident
/// integrity metadata and only queues restores that pass checksum + SQLite validation.
/// </summary>
public static class BackupEndpoints
{
    public static void MapBackupEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin");
        admin.MapPost("/backup", CreateBackup);
        admin.MapPost("/restore", RestoreBackup);
        admin.MapGet("/backups", ListBackups);
    }

    private static async Task<IResult> CreateBackup(
        HttpContext httpContext,
        ISqliteConnectionFactory dbFactory,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Backup");
        var backupDir = GatewayPaths.BackupsDirectory;
        Directory.CreateDirectory(backupDir);

        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
        var backupFile = Path.Combine(backupDir, $"edgegateway_{timestamp}.db");

        try
        {
            using var conn = dbFactory.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"VACUUM INTO '{backupFile.Replace("'", "''", StringComparison.Ordinal)}';";
            await cmd.ExecuteNonQueryAsync(ct);

            var metadata = await BackupArtifactIntegrity.CreateMetadataAsync(
                backupFile,
                cancellationToken: ct);
            logger.LogInformation(
                "Verified backup created: {File} ({Size} bytes, SHA256 {Sha256}, release {Major}.{Minor}/schema {Schema})",
                backupFile,
                metadata.SizeBytes,
                metadata.Sha256,
                metadata.Release.ProductMajor,
                metadata.Release.ProductMinor,
                metadata.Release.SchemaVersion);

            return Results.Ok(new BackupResponse
            {
                FileName = metadata.FileName,
                Path = backupFile,
                SizeBytes = metadata.SizeBytes,
                CreatedAt = metadata.CreatedAtUtc.UtcDateTime,
                Sha256 = metadata.Sha256,
                Verified = true,
                ProductMajor = metadata.Release.ProductMajor,
                ProductMinor = metadata.Release.ProductMinor,
                SchemaVersion = metadata.Release.SchemaVersion
            });
        }
        catch (Exception ex)
        {
            TryDeleteBackupArtifacts(backupFile);
            logger.LogError(ex, "Backup creation failed.");
            return Results.Problem(
                detail: $"Backup failed: {ex.Message}",
                statusCode: 500);
        }
    }

    private static async Task<IResult> RestoreBackup(
        HttpContext httpContext,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory,
        RestoreRequest request,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Backup");

        if (string.IsNullOrWhiteSpace(request.FileName))
            return Results.BadRequest(new ErrorResponse { Error = "FileName is required." });

        var backupDir = GatewayPaths.BackupsDirectory;
        var requestedName = request.FileName;
        if (!IsSafeBackupFileName(requestedName))
        {
            logger.LogWarning("Path traversal or invalid backup filename rejected: {File}", requestedName);
            return Results.BadRequest(new ErrorResponse { Error = "Invalid backup file name." });
        }

        var backupFile = Path.GetFullPath(Path.Combine(backupDir, requestedName));
        var fullBackupDir = Path.GetFullPath(backupDir + Path.DirectorySeparatorChar);
        if (!backupFile.StartsWith(fullBackupDir, StringComparison.Ordinal))
        {
            logger.LogWarning("Backup path escaped backup directory: {File}", requestedName);
            return Results.BadRequest(new ErrorResponse { Error = "Invalid backup file name." });
        }

        if (!File.Exists(backupFile)) return Results.NotFound();

        var validation = await BackupArtifactIntegrity.ValidateAsync(backupFile, ct);
        if (!validation.IsValid || validation.Metadata is null)
        {
            logger.LogWarning("Restore rejected for unverified backup {File}: {Reason}", requestedName, validation.Error);
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Backup cannot be restored safely: {validation.Error}"
            });
        }

        try
        {
            var pending = await PendingRestoreBootstrap.QueueAsync(backupFile, cancellationToken: ct);
            logger.LogWarning(
                "Verified restore queued for '{Backup}' (SHA256 {Sha256}). Gateway shutdown will begin after this response is flushed.",
                requestedName, pending.Sha256);

            // The Docker/systemd supervisor owns process restart. Stopping only after
            // the HTTP response completes prevents the browser from seeing a false
            // network error while guaranteeing that the queued restore is applied
            // before SQLite opens on the replacement process.
            httpContext.Response.OnCompleted(() =>
            {
                lifetime.StopApplication();
                return Task.CompletedTask;
            });

            return Results.Ok(new RestoreResponse
            {
                Message = "Verified restore queued. Gateway restart has been requested; the restore will be applied before SQLite opens.",
                BackupFile = requestedName,
                RequiresRestart = true,
                Sha256 = pending.Sha256
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to queue restore for {Backup}.", requestedName);
            return Results.Problem(
                detail: $"Restore could not be queued: {ex.Message}",
                statusCode: 500);
        }
    }

    private static async Task<IResult> ListBackups(CancellationToken ct)
    {
        var backupDir = GatewayPaths.BackupsDirectory;
        if (!Directory.Exists(backupDir)) return Results.Ok(new List<BackupInfo>());

        var result = new List<BackupInfo>();
        foreach (var file in Directory.GetFiles(backupDir, "edgegateway_*.db")
                     .Select(path => new FileInfo(path))
                     .OrderByDescending(file => file.CreationTimeUtc))
        {
            var validation = await BackupArtifactIntegrity.ValidateAsync(file.FullName, ct);
            result.Add(new BackupInfo
            {
                FileName = file.Name,
                SizeBytes = file.Length,
                CreatedAt = file.CreationTimeUtc,
                Verified = validation.IsValid,
                Sha256 = validation.Metadata?.Sha256,
                IntegrityError = validation.Error,
                ProductMajor = validation.Metadata?.Release.ProductMajor,
                ProductMinor = validation.Metadata?.Release.ProductMinor,
                SchemaVersion = validation.Metadata?.Release.SchemaVersion
            });
        }

        return Results.Ok(result);
    }

    private static bool IsSafeBackupFileName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && !fileName.Contains("..", StringComparison.Ordinal)
        && !fileName.Contains('/', StringComparison.Ordinal)
        && !fileName.Contains('\\', StringComparison.Ordinal)
        && !Path.IsPathRooted(fileName)
        && string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)
        && fileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase);

    private static void TryDeleteBackupArtifacts(string backupFile)
    {
        try
        {
            if (File.Exists(backupFile)) File.Delete(backupFile);
            var metadataPath = BackupArtifactIntegrity.MetadataPath(backupFile);
            if (File.Exists(metadataPath)) File.Delete(metadataPath);
        }
        catch
        {
            // Best effort cleanup after a failed backup; the invalid artifact remains
            // non-restorable because it lacks matching integrity metadata.
        }
    }
}

public sealed class RestoreRequest
{
    public string FileName { get; set; } = string.Empty;
}

public sealed class BackupResponse
{
    public string FileName { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public bool Verified { get; set; }
    public int ProductMajor { get; set; }
    public int ProductMinor { get; set; }
    public int SchemaVersion { get; set; }
}

public sealed class BackupInfo
{
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool Verified { get; set; }
    public string? Sha256 { get; set; }
    public string? IntegrityError { get; set; }
    public int? ProductMajor { get; set; }
    public int? ProductMinor { get; set; }
    public int? SchemaVersion { get; set; }
}

public sealed class RestoreResponse
{
    public string Message { get; set; } = string.Empty;
    public string BackupFile { get; set; } = string.Empty;
    public bool RequiresRestart { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}
