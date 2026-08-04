using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Database Backup & Restore admin endpoints.
/// Uses SQLite's VACUUM INTO command for safe hot-backup (non-blocking read operations).
/// Protected by JwtAuthMiddleware via /api/admin path prefix.
/// </summary>
public static class BackupEndpoints
{
    /// <summary>Registers backup/restore endpoints under /api/admin.</summary>
    public static void MapBackupEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/api/admin");
        admin.MapPost("/backup", CreateBackup);
        admin.MapPost("/restore", RestoreBackup);
        admin.MapGet("/backups", ListBackups);
    }

    // ---------------------------------------------------------------- Backup

    private static async Task<IResult> CreateBackup(
        HttpContext httpContext,
        ISqliteConnectionFactory dbFactory,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Backup");
        // Yedekler KALICI birime yazılır. Daha önce Directory.GetCurrentDirectory()
        // (konteynerde /app) kullanılıyordu; bu dizin birime bağlı olmadığından
        // konteyner yeniden oluşturulduğunda tüm yedekler kayboluyordu.
        var backupDir = GatewayPaths.BackupsDirectory;
        Directory.CreateDirectory(backupDir);

        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var backupFile = Path.Combine(backupDir, $"edgegateway_{timestamp}.db");

        try
        {
            // Use SQLite VACUUM INTO for a consistent, non-blocking hot backup.
            // The original database remains fully operational during the copy.
            using var conn = dbFactory.CreateConnection();
            conn.Open();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"VACUUM INTO '{backupFile.Replace("'", "''")}';";
            await cmd.ExecuteNonQueryAsync(ct);

            var fileInfo = new FileInfo(backupFile);
            logger.LogInformation(
                "Backup created successfully: {File} ({Size} bytes)",
                backupFile, fileInfo.Length);

            // Retrieve compression ratio from query
            long sizeBytes = fileInfo.Length;

            return Results.Ok(new BackupResponse
            {
                FileName = Path.GetFileName(backupFile),
                Path = backupFile,
                SizeBytes = sizeBytes,
                CreatedAt = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Backup creation failed.");
            return Results.Problem(
                detail: $"Backup failed: {ex.Message}",
                statusCode: 500);
        }
    }

    // ---------------------------------------------------------------- Restore

    private static IResult RestoreBackup(
        HttpContext httpContext,
        ILoggerFactory loggerFactory,
        RestoreRequest request)
    {
        var logger = loggerFactory.CreateLogger("Backup");

        if (string.IsNullOrWhiteSpace(request.FileName))
        {
            return Results.BadRequest(new ErrorResponse { Error = "FileName is required." });
        }

        var backupDir = GatewayPaths.BackupsDirectory;

        // Güvenlik: yol geçişini (path traversal) engelle.
        // Dosya adı yalnızca bir ad olmalıdır — dizin ayırıcı veya ".." içeremez.
        var requestedName = request.FileName;
        if (requestedName.Contains("..", StringComparison.Ordinal)
            || requestedName.Contains('/', StringComparison.Ordinal)
            || requestedName.Contains('\\', StringComparison.Ordinal)
            || Path.IsPathRooted(requestedName)
            || !string.Equals(Path.GetFileName(requestedName), requestedName, StringComparison.Ordinal))
        {
            logger.LogWarning("Path traversal attempt detected: {File}", requestedName);
            return Results.BadRequest(new ErrorResponse { Error = "Invalid backup file name." });
        }

        var backupFile = Path.Combine(backupDir, requestedName);

        // Çözümlenmiş tam yolun yedek dizininin ALTINDA kaldığını doğrula.
        var fullBackupDir = Path.GetFullPath(backupDir + Path.DirectorySeparatorChar);
        if (!Path.GetFullPath(backupFile).StartsWith(fullBackupDir, StringComparison.Ordinal))
        {
            logger.LogWarning("Path traversal attempt detected: {File}", requestedName);
            return Results.BadRequest(new ErrorResponse { Error = "Invalid backup file name." });
        }

        if (!File.Exists(backupFile))
        {
            return Results.NotFound();
        }

        // Restore is a dangerous operation — log it and return instructions.
        // The actual restore requires stopping the gateway and replacing the database file.
        // We provide a controlled mechanism: write a restore marker file that the
        // watchdog process can pick up on the next restart cycle.
        var markerFile = Path.Combine(GatewayPaths.DataRoot, ".restore_marker");
        File.WriteAllText(markerFile, backupFile);

        logger.LogWarning(
            "Restore marker created for '{Backup}'. Gateway will restore on next restart.",
            backupFile);

        return Results.Ok(new RestoreResponse
        {
            Message = "Restore marker created. Gateway will restore from backup on next restart.",
            BackupFile = requestedName,
            RequiresRestart = true
        });
    }

    // ---------------------------------------------------------------- List Backups

    private static IResult ListBackups()
    {
        var backupDir = GatewayPaths.BackupsDirectory;
        if (!Directory.Exists(backupDir))
        {
            return Results.Ok(new List<BackupInfo>());
        }

        var files = Directory.GetFiles(backupDir, "edgegateway_*.db")
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.CreationTimeUtc)
            .Select(f => new BackupInfo
            {
                FileName = f.Name,
                SizeBytes = f.Length,
                CreatedAt = f.CreationTimeUtc
            })
            .ToList();

        return Results.Ok(files);
    }
}

// ----------------------------------------------------------- Request / Response DTOs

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
}

public sealed class BackupInfo
{
    public string FileName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class RestoreResponse
{
    public string Message { get; set; } = string.Empty;
    public string BackupFile { get; set; } = string.Empty;
    public bool RequiresRestart { get; set; }
}