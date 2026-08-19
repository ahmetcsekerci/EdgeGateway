using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Host.Api;
using Microsoft.Extensions.Hosting;

namespace EdgeGateway.Host.Deployment;

public static class RecoveryPlanStates
{
    public const string Staged = "Staged";
    public const string Queued = "Queued";
    public const string Completed = "Completed";
}

public sealed record RecoveryPreflightReport(
    bool Accepted,
    string BackupFile,
    string? Sha256,
    long? SizeBytes,
    DateTimeOffset? BackupCreatedAtUtc,
    ReleaseIdentity? BackupRelease,
    ReleaseIdentity CurrentRelease,
    string Compatibility,
    string? Error,
    bool RestoreAlreadyPending);

public sealed record RecoveryPlan(
    int FormatVersion,
    string PlanId,
    string BackupFile,
    string Sha256,
    ReleaseIdentity BackupRelease,
    string Actor,
    string Reason,
    string Source,
    DateTimeOffset StagedAtUtc,
    string State,
    DateTimeOffset? QueuedAtUtc);

public sealed record RecoveryStatus(
    string Phase,
    RecoveryPlan? Plan,
    PendingRestoreRequest? PendingRestore,
    RestoreExecutionResult? LastRestoreResult,
    bool RollbackAvailable,
    string? RollbackBackup,
    string? Detail);

public sealed class RecoveryStageRequest
{
    public string FileName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class RecoveryExecuteRequest
{
    public string PlanId { get; set; } = string.Empty;
}

public sealed class RecoveryRollbackStageRequest
{
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Orchestrates the hardened PendingRestoreBootstrap through a human-reviewable
/// preflight -> stage -> execute workflow. It never copies the database itself.
/// State-changing commands are recorded in the tamper-evident recovery audit ledger.
/// </summary>
public sealed class RecoveryOrchestrator(
    IConfiguration configuration,
    TimeProvider timeProvider,
    RecoveryAuditStore? auditStore = null)
{
    public const int PlanFormatVersion = 1;
    private const string PlanFileName = "recovery-plan.json";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<RecoveryPreflightReport> PreflightAsync(
        string fileName,
        CancellationToken cancellationToken = default)
    {
        string backupPath;
        try
        {
            backupPath = ResolveBackupPath(fileName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return Rejected(fileName, ex.Message);
        }

        if (File.Exists(PendingMarkerPath()))
            return Rejected(fileName, "Another verified restore is already queued and awaiting gateway restart.", pending: true);

        var validation = await BackupArtifactIntegrity.ValidateAsync(backupPath, cancellationToken);
        if (!validation.IsValid || validation.Metadata is null)
            return Rejected(fileName, validation.Error ?? "Backup failed integrity validation.");

        var compatibility = ReleaseCompatibilityPolicy.Evaluate(
            ReleaseCatalog.Current,
            validation.Metadata.Release,
            allowExplicitDowngrade: false);
        if (!compatibility.CanStart)
        {
            return new RecoveryPreflightReport(
                false,
                validation.Metadata.FileName,
                validation.Metadata.Sha256,
                validation.Metadata.SizeBytes,
                validation.Metadata.CreatedAtUtc,
                validation.Metadata.Release,
                ReleaseCatalog.Current,
                compatibility.Decision.ToString(),
                compatibility.Reason,
                false);
        }

        return new RecoveryPreflightReport(
            true,
            validation.Metadata.FileName,
            validation.Metadata.Sha256,
            validation.Metadata.SizeBytes,
            validation.Metadata.CreatedAtUtc,
            validation.Metadata.Release,
            ReleaseCatalog.Current,
            compatibility.Decision.ToString(),
            null,
            false);
    }

    public async Task<RecoveryPlan> StageAsync(
        string fileName,
        string? reason,
        string actor,
        string source = "BackupRestore",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Authenticated actor is required.", nameof(actor));
        var normalizedActor = actor.Trim();
        var normalizedReason = NormalizeReason(reason);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var preflight = await PreflightAsync(fileName, cancellationToken);
            if (!preflight.Accepted || preflight.Sha256 is null || preflight.BackupRelease is null)
            {
                await AuditFailureAsync(
                    normalizedActor, "Stage", fileName, null, normalizedReason,
                    preflight.Error ?? "Backup preflight failed.", cancellationToken);
                throw new InvalidOperationException(preflight.Error ?? "Backup preflight failed.");
            }

            var current = await LoadPlanAsync(cancellationToken);
            if (current is { State: RecoveryPlanStates.Queued } && File.Exists(PendingMarkerPath()))
            {
                const string detail = "A recovery plan is already queued and awaiting restart.";
                await AuditFailureAsync(normalizedActor, "Stage", preflight.BackupFile, preflight.Sha256, normalizedReason, detail, cancellationToken);
                throw new InvalidOperationException(detail);
            }

            var plan = new RecoveryPlan(
                PlanFormatVersion,
                Guid.NewGuid().ToString("N"),
                preflight.BackupFile,
                preflight.Sha256,
                preflight.BackupRelease,
                normalizedActor,
                normalizedReason,
                source,
                timeProvider.GetUtcNow(),
                RecoveryPlanStates.Staged,
                null);

            // Audit authorization before persisting the state-changing plan. If the
            // ledger is corrupt/unwritable, staging fails closed and no plan is saved.
            await RequireAuditAsync(
                normalizedActor,
                source == "RollbackLastRestore" ? "RollbackStage" : "Stage",
                "Authorized",
                plan.PlanId,
                plan.BackupFile,
                plan.Sha256,
                plan.Reason,
                "Verified recovery plan authorized for staging.",
                cancellationToken);
            await SavePlanAsync(plan, cancellationToken);
            return plan;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RecoveryPlan> ExecuteAsync(
        string planId,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(planId)) throw new ArgumentException("Plan ID is required.", nameof(planId));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(PendingMarkerPath()))
                throw new InvalidOperationException("A verified restore is already queued and awaiting restart.");

            var plan = await LoadPlanAsync(cancellationToken)
                ?? throw new InvalidOperationException("No staged recovery plan exists.");
            var commandActor = string.IsNullOrWhiteSpace(actor) ? plan.Actor : actor.Trim();
            if (!string.Equals(plan.PlanId, planId.Trim(), StringComparison.Ordinal))
            {
                await AuditFailureAsync(commandActor, "Execute", plan.BackupFile, plan.Sha256, plan.Reason,
                    "Recovery plan ID does not match the currently staged plan.", cancellationToken, plan.PlanId);
                throw new InvalidOperationException("Recovery plan ID does not match the currently staged plan.");
            }
            if (!string.Equals(plan.State, RecoveryPlanStates.Staged, StringComparison.Ordinal))
            {
                var detail = $"Recovery plan is in '{plan.State}' state and cannot be executed.";
                await AuditFailureAsync(commandActor, "Execute", plan.BackupFile, plan.Sha256, plan.Reason, detail, cancellationToken, plan.PlanId);
                throw new InvalidOperationException(detail);
            }

            var preflight = await PreflightAsync(plan.BackupFile, cancellationToken);
            if (!preflight.Accepted || preflight.Sha256 is null)
            {
                await AuditFailureAsync(commandActor, "Execute", plan.BackupFile, plan.Sha256, plan.Reason,
                    preflight.Error ?? "Backup revalidation failed before execute.", cancellationToken, plan.PlanId);
                throw new InvalidOperationException(preflight.Error ?? "Backup revalidation failed before execute.");
            }
            if (!string.Equals(preflight.Sha256, plan.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                const string detail = "Backup changed after staging. Recovery execution is blocked.";
                await AuditFailureAsync(commandActor, "Execute", plan.BackupFile, preflight.Sha256, plan.Reason, detail, cancellationToken, plan.PlanId);
                throw new InvalidOperationException(detail);
            }

            // A destructive restart-bound operation may proceed only after its exact
            // plan/hash/actor have been durably appended to the audit chain.
            await RequireAuditAsync(
                commandActor,
                "Execute",
                "Authorized",
                plan.PlanId,
                plan.BackupFile,
                plan.Sha256,
                plan.Reason,
                "Recovery execution authorized; backup was revalidated against the staged SHA-256.",
                cancellationToken);

            var backupPath = ResolveBackupPath(plan.BackupFile);
            var pending = await PendingRestoreBootstrap.QueueAsync(
                backupPath,
                DataRoot(),
                cancellationToken);
            if (!string.Equals(pending.Sha256, plan.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Queued restore identity differs from staged recovery plan.");

            var queued = plan with
            {
                State = RecoveryPlanStates.Queued,
                QueuedAtUtc = timeProvider.GetUtcNow(),
            };
            await SavePlanAsync(queued, cancellationToken);
            await BestEffortAuditAsync(
                commandActor,
                "Execute",
                "Queued",
                queued.PlanId,
                queued.BackupFile,
                queued.Sha256,
                queued.Reason,
                "Verified restore marker persisted. Gateway restart is required.",
                cancellationToken);
            return queued;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RecoveryPlan> StageLastRollbackAsync(
        string? reason,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var result = await LoadLastRestoreResultAsync(cancellationToken);
        if (result is null)
        {
            await AuditFailureAsync(actor, "RollbackStage", null, null, reason, "No completed restore result exists.", cancellationToken);
            throw new InvalidOperationException("No completed restore result exists.");
        }
        if (string.IsNullOrWhiteSpace(result.RollbackBackup))
        {
            await AuditFailureAsync(actor, "RollbackStage", null, null, reason, "The last restore did not produce a rollback backup.", cancellationToken);
            throw new InvalidOperationException("The last restore did not produce a rollback backup.");
        }

        return await StageAsync(
            result.RollbackBackup,
            string.IsNullOrWhiteSpace(reason)
                ? $"Rollback of restore '{result.RestoredBackup}'."
                : reason,
            actor,
            source: "RollbackLastRestore",
            cancellationToken);
    }

    public async Task<RecoveryStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var plan = await LoadPlanAsync(cancellationToken);
        var pending = await LoadPendingRestoreAsync(cancellationToken);
        var result = await LoadLastRestoreResultAsync(cancellationToken);

        if (plan is null)
        {
            return new RecoveryStatus(
                "Idle",
                null,
                pending,
                result,
                HasRollback(result),
                result?.RollbackBackup,
                pending is null ? "No recovery plan is staged." : "A restore marker exists without a recovery plan; inspect legacy restore state.");
        }

        if (string.Equals(plan.State, RecoveryPlanStates.Queued, StringComparison.Ordinal)
            && pending is null
            && result is not null
            && string.Equals(result.RestoredBackup, plan.BackupFile, StringComparison.Ordinal)
            && string.Equals(result.Sha256, plan.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            var completed = plan with { State = RecoveryPlanStates.Completed };
            await SavePlanAsync(completed, cancellationToken);
            await BestEffortAuditAsync(
                "system",
                "RestoreStartup",
                "Completed",
                completed.PlanId,
                completed.BackupFile,
                completed.Sha256,
                completed.Reason,
                $"Startup restore completed. Rollback artifact: {result.RollbackBackup ?? "none"}.",
                cancellationToken);
            return new RecoveryStatus(
                RecoveryPlanStates.Completed,
                completed,
                null,
                result,
                HasRollback(result),
                result.RollbackBackup,
                "Restore completed during gateway startup. The pre-restore database is available as a verified rollback artifact when listed.");
        }

        return new RecoveryStatus(
            plan.State,
            plan,
            pending,
            result,
            HasRollback(result),
            result?.RollbackBackup,
            plan.State == RecoveryPlanStates.Queued
                ? "Restore is queued. Gateway restart is required; startup will revalidate the selected backup before replacement."
                : "Recovery plan is staged and has not modified the running database.");
    }

    private async Task RequireAuditAsync(
        string actor,
        string action,
        string outcome,
        string? planId,
        string? backupFile,
        string? sha256,
        string? reason,
        string? detail,
        CancellationToken cancellationToken)
    {
        if (auditStore is null) return;
        await auditStore.AppendAsync(actor, action, outcome, planId, backupFile, sha256, reason, detail, cancellationToken);
    }

    private async Task BestEffortAuditAsync(
        string actor,
        string action,
        string outcome,
        string? planId,
        string? backupFile,
        string? sha256,
        string? reason,
        string? detail,
        CancellationToken cancellationToken)
    {
        if (auditStore is null) return;
        try
        {
            await auditStore.AppendAsync(actor, action, outcome, planId, backupFile, sha256, reason, detail, cancellationToken);
        }
        catch
        {
            // Authorization was already written before the state mutation. A secondary
            // outcome entry must not turn a successfully queued recovery into a false
            // API failure. Ledger integrity remains visible through /history.
        }
    }

    private Task AuditFailureAsync(
        string actor,
        string action,
        string? backupFile,
        string? sha256,
        string? reason,
        string detail,
        CancellationToken cancellationToken,
        string? planId = null) =>
        RequireAuditAsync(actor, action, "Rejected", planId, backupFile, sha256, reason, detail, cancellationToken);

    private RecoveryPreflightReport Rejected(string? fileName, string error, bool pending = false) => new(
        false,
        string.IsNullOrWhiteSpace(fileName) ? string.Empty : fileName.Trim(),
        null,
        null,
        null,
        null,
        ReleaseCatalog.Current,
        "Rejected",
        error,
        pending);

    private string ResolveBackupPath(string fileName)
    {
        ValidateBackupFileName(fileName);
        var backupDirectory = BackupDirectory();
        var full = Path.GetFullPath(Path.Combine(backupDirectory, fileName));
        var prefix = Path.GetFullPath(backupDirectory + Path.DirectorySeparatorChar);
        if (!full.StartsWith(prefix, StringComparison.Ordinal))
            throw new InvalidDataException("Backup path resolved outside the backup directory.");
        return full;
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
            throw new InvalidDataException("Invalid backup file name.");
    }

    private static string NormalizeReason(string? reason)
    {
        var value = (reason ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (value.Length > 500) throw new ArgumentException("Recovery reason may not exceed 500 characters.", nameof(reason));
        return string.IsNullOrWhiteSpace(value) ? "Operator-requested recovery." : value;
    }

    private string DataRoot() => ReleaseStateBootstrap.ResolveStateRoot(configuration);
    private string BackupDirectory() => Path.Combine(DataRoot(), "backups");
    private string PlanPath() => Path.Combine(DataRoot(), "recovery", PlanFileName);
    private string PendingMarkerPath() => Path.Combine(DataRoot(), PendingRestoreBootstrap.MarkerFileName);
    private string RestoreResultPath() => Path.Combine(DataRoot(), PendingRestoreBootstrap.ResultFileName);

    private async Task<RecoveryPlan?> LoadPlanAsync(CancellationToken cancellationToken)
    {
        var path = PlanPath();
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        var plan = await JsonSerializer.DeserializeAsync(
            stream,
            RecoveryJsonContext.Default.RecoveryPlan,
            cancellationToken);
        if (plan is null || plan.FormatVersion != PlanFormatVersion)
            throw new InvalidDataException("Recovery plan is empty or has an unsupported format.");
        return plan;
    }

    private async Task SavePlanAsync(RecoveryPlan plan, CancellationToken cancellationToken)
    {
        var path = PlanPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, plan, RecoveryJsonContext.Default.RecoveryPlan, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private async Task<PendingRestoreRequest?> LoadPendingRestoreAsync(CancellationToken cancellationToken)
    {
        var path = PendingMarkerPath();
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync(
            stream,
            RecoveryJsonContext.Default.PendingRestoreRequest,
            cancellationToken);
    }

    private async Task<RestoreExecutionResult?> LoadLastRestoreResultAsync(CancellationToken cancellationToken)
    {
        var path = RestoreResultPath();
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync(
            stream,
            RecoveryJsonContext.Default.RestoreExecutionResult,
            cancellationToken);
    }

    private bool HasRollback(RestoreExecutionResult? result) =>
        result is { RollbackBackup: not null }
        && File.Exists(Path.Combine(BackupDirectory(), result.RollbackBackup));
}

public static class RecoveryEndpoints
{
    public static void MapRecoveryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/recovery")
            .RequireAuthorization(RbacPolicies.RequireAdmin);
        group.MapGet("/status", Status);
        group.MapGet("/history", History);
        group.MapPost("/preflight", Preflight);
        group.MapPost("/stage", Stage);
        group.MapPost("/execute", Execute);
        group.MapPost("/rollback-last/stage", StageRollback);
    }

    private static Task<RecoveryStatus> Status(
        RecoveryOrchestrator service,
        CancellationToken cancellationToken) =>
        service.GetStatusAsync(cancellationToken);

    private static Task<RecoveryAuditHistory> History(
        RecoveryAuditStore audit,
        int? limit,
        CancellationToken cancellationToken) =>
        audit.ReadAsync(Math.Clamp(limit ?? 100, 1, 500), cancellationToken);

    private static async Task<IResult> Preflight(
        HttpContext http,
        RecoveryOrchestrator service,
        RecoveryAuditStore audit,
        RecoveryStageRequest request,
        CancellationToken cancellationToken)
    {
        var actor = JwtIdentity.ResolveUser(http.User);
        var report = await service.PreflightAsync(request.FileName, cancellationToken);
        await audit.AppendAsync(
            actor,
            "Preflight",
            report.Accepted ? "Accepted" : "Rejected",
            backupFile: report.BackupFile,
            sha256: report.Sha256,
            reason: request.Reason,
            detail: report.Error ?? $"Compatibility={report.Compatibility}.",
            cancellationToken: cancellationToken);
        return Results.Ok(report);
    }

    private static async Task<IResult> Stage(
        HttpContext http,
        RecoveryOrchestrator service,
        RecoveryStageRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.StageAsync(
                request.FileName,
                request.Reason,
                JwtIdentity.ResolveUser(http.User),
                cancellationToken: cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> Execute(
        HttpContext http,
        RecoveryOrchestrator service,
        IHostApplicationLifetime lifetime,
        RecoveryExecuteRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var plan = await service.ExecuteAsync(
                request.PlanId,
                JwtIdentity.ResolveUser(http.User),
                cancellationToken);
            http.Response.OnCompleted(() =>
            {
                lifetime.StopApplication();
                return Task.CompletedTask;
            });
            return Results.Ok(new RecoveryExecuteResponse(
                plan.PlanId,
                plan.BackupFile,
                plan.Sha256,
                true,
                "Verified recovery plan queued. Gateway restart was requested; restore will execute before SQLite opens."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> StageRollback(
        HttpContext http,
        RecoveryOrchestrator service,
        RecoveryRollbackStageRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.StageLastRollbackAsync(
                request.Reason,
                JwtIdentity.ResolveUser(http.User),
                cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }
}

public sealed record RecoveryExecuteResponse(
    string PlanId,
    string BackupFile,
    string Sha256,
    bool RequiresRestart,
    string Message);

public static class RecoveryRuntimeRegistration
{
    public static IServiceCollection AddRecoveryRuntime(this IServiceCollection services)
    {
        services.AddSingleton<RecoveryAuditStore>();
        services.AddSingleton<RecoveryOrchestrator>();
        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, RecoveryJsonContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, RecoveryAuditJsonContext.Default);
        });
        return services;
    }

    public static WebApplication MapRecoveryRuntime(this WebApplication app)
    {
        app.MapRecoveryEndpoints();
        return app;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RecoveryPreflightReport))]
[JsonSerializable(typeof(RecoveryPlan))]
[JsonSerializable(typeof(RecoveryStatus))]
[JsonSerializable(typeof(RecoveryStageRequest))]
[JsonSerializable(typeof(RecoveryExecuteRequest))]
[JsonSerializable(typeof(RecoveryRollbackStageRequest))]
[JsonSerializable(typeof(RecoveryExecuteResponse))]
[JsonSerializable(typeof(PendingRestoreRequest))]
[JsonSerializable(typeof(RestoreExecutionResult))]
internal sealed partial class RecoveryJsonContext : JsonSerializerContext;
