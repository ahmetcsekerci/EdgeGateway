using EdgeGateway.Host.Deployment;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Database backup endpoints. Direct restore is intentionally retired: restore execution
/// must go through /api/admin/recovery preflight -> stage -> execute so a selected
/// backup is locked to its verified SHA-256 before restart is requested.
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

    private static IResult RestoreBackup()
    {
        return Results.Conflict(new ErrorResponse
        {
            Error = "Direct restore has been retired. Use the staged recovery workflow: POST /api/admin/recovery/preflight, then /stage, then /execute."
        });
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
