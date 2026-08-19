using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Field;

public sealed record FieldAdapterReadiness(
    string InstanceName,
    string AdapterType,
    string Health,
    bool AutoStart,
    DateTime? LastSuccessfulRead,
    long SuccessfulReadCount,
    long FailedReadCount);

public sealed record RecoveryDrillEvidence(
    long Id,
    DateTimeOffset ExecutedAtUtc,
    string Actor,
    string BackupFile,
    string BackupSha256,
    int ObservedRtoSeconds,
    bool RestoreVerified,
    string Note);

public sealed record FieldHardeningSnapshot(
    DateTimeOffset GeneratedAtUtc,
    bool Ready,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    bool DatabaseHealthy,
    string DatabaseDetail,
    long DiskFreeBytes,
    double DiskFreePercent,
    bool PreviousShutdownUnclean,
    double MaximumClockDiscontinuitySeconds,
    IReadOnlyList<FieldAdapterReadiness> Adapters,
    string? LatestVerifiedBackup,
    DateTimeOffset? LatestVerifiedBackupAtUtc,
    RecoveryDrillEvidence? LatestRecoveryDrill,
    bool PendingRecovery,
    bool PendingConfigurationActivation,
    bool InterruptedConfigurationTransaction);

public sealed class RecordRecoveryDrillRequest
{
    public string BackupFile { get; set; } = string.Empty;
    public int ObservedRtoSeconds { get; set; }
    public bool RestoreVerified { get; set; }
    public string Note { get; set; } = string.Empty;
}

public sealed class FieldRuntimeGuardState
{
    private readonly object _gate = new();
    public bool PreviousShutdownUnclean { get; internal set; }
    public double MaximumClockDiscontinuitySeconds { get; internal set; }
    public DateTimeOffset StartedAtUtc { get; internal set; }

    internal void ObserveClockDiscontinuity(double seconds)
    {
        lock (_gate)
        {
            if (seconds > MaximumClockDiscontinuitySeconds)
                MaximumClockDiscontinuitySeconds = seconds;
        }
    }
}

/// <summary>
/// Leaves a durable runtime marker behind on an unclean process termination and measures
/// wall-clock discontinuity against Stopwatch monotonic time. It never manipulates field
/// networks or process devices; it only records evidence for readiness decisions.
/// </summary>
public sealed class FieldRuntimeGuardHostedService(
    IConfiguration configuration,
    FieldRuntimeGuardState state,
    ILogger<FieldRuntimeGuardHostedService> logger) : BackgroundService
{
    private string MarkerPath => Path.Combine(ReleaseStateBootstrap.ResolveStateRoot(configuration), "field-runtime-active.json");

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        state.PreviousShutdownUnclean = File.Exists(MarkerPath);
        state.StartedAtUtc = DateTimeOffset.UtcNow;
        WriteMarker();
        if (state.PreviousShutdownUnclean)
            logger.LogWarning("Previous EdgeGateway runtime did not remove its clean-shutdown marker. Power loss, kill, or process crash is suspected.");
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var previousWall = DateTimeOffset.UtcNow;
        var previousMono = Stopwatch.GetTimestamp();
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            var wall = DateTimeOffset.UtcNow;
            var mono = Stopwatch.GetTimestamp();
            var monotonicElapsed = TimeSpan.FromSeconds((mono - previousMono) / (double)Stopwatch.Frequency);
            var wallElapsed = wall - previousWall;
            var discontinuity = Math.Abs((wallElapsed - monotonicElapsed).TotalSeconds);
            state.ObserveClockDiscontinuity(discontinuity);
            previousWall = wall;
            previousMono = mono;
            WriteMarker();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try { if (File.Exists(MarkerPath)) File.Delete(MarkerPath); }
        catch (Exception ex) { logger.LogWarning(ex, "Clean-shutdown runtime marker could not be removed."); }
    }

    private void WriteMarker()
    {
        try
        {
            BackupArtifactIntegrity.WriteJsonAtomicallyAsync(MarkerPath, new
            {
                processId = Environment.ProcessId,
                startedAtUtc = state.StartedAtUtc,
                heartbeatAtUtc = DateTimeOffset.UtcNow,
                maximumClockDiscontinuitySeconds = state.MaximumClockDiscontinuitySeconds
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) { logger.LogWarning(ex, "Field runtime evidence marker could not be persisted."); }
    }
}

public sealed class FieldHardeningService(
    IConfiguration configuration,
    ISqliteConnectionFactory db,
    ProtocolAdapterRegistry registry,
    FieldRuntimeGuardState runtimeGuard,
    FieldSecurityService security,
    ILogger<FieldHardeningService> logger)
{
    private const string DrillSchema = """
        CREATE TABLE IF NOT EXISTS recovery_drill_evidence(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            executed_at_utc TEXT NOT NULL,
            actor TEXT NOT NULL,
            backup_file TEXT NOT NULL,
            backup_sha256 TEXT NOT NULL,
            observed_rto_seconds INTEGER NOT NULL,
            restore_verified INTEGER NOT NULL,
            note TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_recovery_drill_evidence_time ON recovery_drill_evidence(executed_at_utc DESC);
        """;

    public async Task<FieldHardeningSnapshot> SnapshotAsync(CancellationToken ct = default)
    {
        var blockers = new List<string>();
        var warnings = new List<string>();
        var databasePath = PendingRestoreBootstrap.ResolveDatabasePath(configuration);
        var databaseHealthy = true;
        var databaseDetail = "SQLite quick_check: ok";
        try { await BackupArtifactIntegrity.EnsureSqliteHealthyAsync(databasePath, ct); }
        catch (Exception ex)
        {
            databaseHealthy = false;
            databaseDetail = ex.Message;
            blockers.Add("SQLite integrity check failed. Process history/configuration cannot be trusted until recovery is completed.");
        }

        var (freeBytes, freePercent) = DiskHeadroom(databasePath);
        var minimumBytes = ReadLong("FieldReadiness:MinimumFreeBytes", 1024L * 1024L * 1024L);
        var minimumPercent = ReadDouble("FieldReadiness:MinimumFreePercent", 5.0);
        if (freeBytes < minimumBytes || freePercent < minimumPercent)
            blockers.Add($"Storage headroom is below the field gate ({freeBytes} bytes / {freePercent:F1}% free).");
        else if (freeBytes < minimumBytes * 2 || freePercent < minimumPercent * 2)
            warnings.Add($"Storage headroom is approaching the minimum gate ({freePercent:F1}% free).");

        var clockLimit = ReadDouble("FieldReadiness:MaximumClockDiscontinuitySeconds", 2.0);
        if (runtimeGuard.MaximumClockDiscontinuitySeconds > clockLimit)
            warnings.Add($"Runtime observed a {runtimeGuard.MaximumClockDiscontinuitySeconds:F3}s wall-clock discontinuity. Verify NTP/time-source health before timestamp-sensitive commissioning.");
        if (runtimeGuard.PreviousShutdownUnclean)
            warnings.Add("Previous runtime appears to have ended without a clean shutdown; review power-loss/restart evidence.");

        var adapters = registry.GetAll().Select(x => new FieldAdapterReadiness(
            x.Configuration.InstanceName,
            x.Adapter.AdapterType,
            x.Adapter.Health.ToString(),
            x.Configuration.AutoStart,
            x.Adapter.LastSuccessfulRead,
            x.Adapter.SuccessfulReadCount,
            x.Adapter.FailedReadCount)).OrderBy(x => x.InstanceName, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var adapter in adapters.Where(x => x.AutoStart && !string.Equals(x.Health, "Healthy", StringComparison.OrdinalIgnoreCase)))
            blockers.Add($"Auto-start adapter '{adapter.InstanceName}' is {adapter.Health}.");

        var fieldSecurity = await security.SnapshotAsync(ct);
        blockers.AddRange(fieldSecurity.Blockers.Select(x => "Security: " + x));
        warnings.AddRange(fieldSecurity.Warnings.Select(x => "Security: " + x));

        var (latestBackup, latestBackupAt) = await LatestVerifiedBackupAsync(ct);
        if (latestBackup is null)
            blockers.Add("No verified SQLite backup is available for rollback/recovery.");
        var latestDrill = LatestRecoveryDrill();
        var drillMaxAgeDays = (int)ReadLong("FieldReadiness:RecoveryDrillMaxAgeDays", 90);
        if (latestDrill is null)
            warnings.Add("No recovery drill evidence is recorded.");
        else if (DateTimeOffset.UtcNow - latestDrill.ExecutedAtUtc > TimeSpan.FromDays(drillMaxAgeDays))
            warnings.Add($"Latest recovery drill is older than {drillMaxAgeDays} days.");
        else if (!latestDrill.RestoreVerified)
            blockers.Add("Latest recovery drill did not verify a successful restore.");

        var stateRoot = ReleaseStateBootstrap.ResolveStateRoot(configuration);
        var pendingRecovery = File.Exists(Path.Combine(stateRoot, PendingRestoreBootstrap.MarkerFileName));
        var packageRoot = Path.Combine(stateRoot, "configuration-packages");
        var pendingActivation = File.Exists(Path.Combine(packageRoot, "configuration-activation-request.json"));
        var interruptedTransaction = File.Exists(Path.Combine(packageRoot, "configuration-activation-transaction.json"));
        if (pendingRecovery) blockers.Add("A recovery restore is queued and not yet completed.");
        if (pendingActivation) blockers.Add("A configuration activation is queued and not yet completed.");
        if (interruptedTransaction) blockers.Add("A coordinated configuration transaction journal is still present; startup recovery must reconcile it.");

        return new FieldHardeningSnapshot(
            DateTimeOffset.UtcNow,
            blockers.Count == 0,
            blockers.Distinct(StringComparer.Ordinal).ToList(),
            warnings.Distinct(StringComparer.Ordinal).ToList(),
            databaseHealthy,
            databaseDetail,
            freeBytes,
            freePercent,
            runtimeGuard.PreviousShutdownUnclean,
            runtimeGuard.MaximumClockDiscontinuitySeconds,
            adapters,
            latestBackup,
            latestBackupAt,
            latestDrill,
            pendingRecovery,
            pendingActivation,
            interruptedTransaction);
    }

    public async Task<RecoveryDrillEvidence> RecordRecoveryDrillAsync(
        string backupFile,
        int observedRtoSeconds,
        bool restoreVerified,
        string note,
        string actor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(backupFile) || Path.GetFileName(backupFile) != backupFile)
            throw new ArgumentException("A backup file name is required.", nameof(backupFile));
        if (observedRtoSeconds is < 1 or > 86400)
            throw new ArgumentOutOfRangeException(nameof(observedRtoSeconds), "Observed RTO must be between 1 second and 24 hours.");
        if (string.IsNullOrWhiteSpace(note) || note.Trim().Length < 10)
            throw new ArgumentException("Recovery drill evidence requires a meaningful note.", nameof(note));

        var path = Path.Combine(GatewayPaths.BackupsDirectory, backupFile);
        var validation = await BackupArtifactIntegrity.ValidateAsync(path, ct);
        if (!validation.IsValid || validation.Metadata is null)
            throw new InvalidOperationException("Recovery drill backup is not a verified restorable artifact: " + validation.Error);

        EnsureDrillSchema();
        using var connection = db.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO recovery_drill_evidence(executed_at_utc,actor,backup_file,backup_sha256,observed_rto_seconds,restore_verified,note)
            VALUES(@at,@actor,@file,@sha,@rto,@verified,@note); SELECT last_insert_rowid();
            """;
        var at = DateTimeOffset.UtcNow;
        command.Parameters.AddWithValue("@at", at.ToString("O"));
        command.Parameters.AddWithValue("@actor", Normalize(actor, "unknown"));
        command.Parameters.AddWithValue("@file", backupFile);
        command.Parameters.AddWithValue("@sha", validation.Metadata.Sha256);
        command.Parameters.AddWithValue("@rto", observedRtoSeconds);
        command.Parameters.AddWithValue("@verified", restoreVerified ? 1 : 0);
        command.Parameters.AddWithValue("@note", Normalize(note, "Recovery drill"));
        var id = Convert.ToInt64(await command.ExecuteScalarAsync(ct));
        logger.LogWarning("Recovery drill evidence recorded by {Actor}: backup {Backup}, RTO {Rto}s, restore verified={Verified}.", actor, backupFile, observedRtoSeconds, restoreVerified);
        return new RecoveryDrillEvidence(id, at, Normalize(actor, "unknown"), backupFile, validation.Metadata.Sha256, observedRtoSeconds, restoreVerified, Normalize(note, "Recovery drill"));
    }

    private void EnsureDrillSchema()
    {
        using var connection = db.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = DrillSchema;
        command.ExecuteNonQuery();
    }

    private RecoveryDrillEvidence? LatestRecoveryDrill()
    {
        EnsureDrillSchema();
        using var connection = db.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,executed_at_utc,actor,backup_file,backup_sha256,observed_rto_seconds,restore_verified,note FROM recovery_drill_evidence ORDER BY id DESC LIMIT 1";
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new RecoveryDrillEvidence(
            reader.GetInt64(0), DateTimeOffset.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetInt32(5), reader.GetInt64(6) != 0, reader.GetString(7));
    }

    private async Task<(string? File, DateTimeOffset? At)> LatestVerifiedBackupAsync(CancellationToken ct)
    {
        if (!Directory.Exists(GatewayPaths.BackupsDirectory)) return (null, null);
        foreach (var file in Directory.GetFiles(GatewayPaths.BackupsDirectory, "edgegateway_*.db")
                     .Select(x => new FileInfo(x)).OrderByDescending(x => x.LastWriteTimeUtc).Take(20))
        {
            var validation = await BackupArtifactIntegrity.ValidateAsync(file.FullName, ct);
            if (validation.IsValid && validation.Metadata is not null)
                return (file.Name, validation.Metadata.CreatedAtUtc);
        }
        return (null, null);
    }

    private static (long FreeBytes, double FreePercent) DiskHeadroom(string databasePath)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(databasePath));
        if (string.IsNullOrWhiteSpace(root)) return (0, 0);
        var drive = new DriveInfo(root);
        var percent = drive.TotalSize <= 0 ? 0 : drive.AvailableFreeSpace * 100.0 / drive.TotalSize;
        return (drive.AvailableFreeSpace, percent);
    }

    private long ReadLong(string key, long fallback) => long.TryParse(configuration[key], out var value) && value >= 0 ? value : fallback;
    private double ReadDouble(string key, double fallback) => double.TryParse(configuration[key], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : fallback;
    private static string Normalize(string? value, string fallback)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length > 1000) normalized = normalized[..1000];
        return string.IsNullOrWhiteSpace(normalized) ? fallback : normalized;
    }
}

public static class FieldHardeningEndpoints
{
    public static void MapFieldHardeningApi(this WebApplication app)
    {
        app.MapGet("/api/system/field-readiness", async (FieldHardeningService service, CancellationToken ct) =>
            Results.Ok(await service.SnapshotAsync(ct))).RequireAuthorization(RbacPolicies.RequireSupervisor);

        app.MapPost("/api/admin/field-readiness/recovery-drill", async (
            RecordRecoveryDrillRequest request,
            FieldHardeningService service,
            HttpContext http,
            CancellationToken ct) =>
        {
            try
            {
                var actor = http.User.FindFirstValue("sub") ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                            ?? http.User.Identity?.Name ?? "unknown";
                return Results.Ok(await service.RecordRecoveryDrillAsync(
                    request.BackupFile, request.ObservedRtoSeconds, request.RestoreVerified, request.Note, actor, ct));
            }
            catch (ArgumentException ex) { return Results.BadRequest(new ErrorResponse { Error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new ErrorResponse { Error = ex.Message }); }
        }).RequireAuthorization(RbacPolicies.RequireAdmin);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FieldAdapterReadiness))]
[JsonSerializable(typeof(List<FieldAdapterReadiness>))]
[JsonSerializable(typeof(RecoveryDrillEvidence))]
[JsonSerializable(typeof(FieldHardeningSnapshot))]
[JsonSerializable(typeof(RecordRecoveryDrillRequest))]
internal sealed partial class FieldHardeningJsonContext : JsonSerializerContext;
