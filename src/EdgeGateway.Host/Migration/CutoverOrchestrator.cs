using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Migration;

public sealed class CutoverOrchestrator(
    CutoverRepository repository,
    BrownfieldMigrationService migrations,
    IMigrationRepository migrationRepository,
    TimeProvider timeProvider)
{
    public async Task<CutoverPlan?> GetLatestAsync(string projectId, CancellationToken ct = default)
    {
        _ = await RequireProjectAsync(projectId, ct);
        return await repository.GetLatestForProjectAsync(projectId, ct);
    }

    public async Task<IReadOnlyList<CutoverEvent>> GetEventsAsync(string projectId, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        return await repository.GetEventsAsync(plan.Id, ct);
    }

    public async Task<CutoverPlan> CreateAsync(
        string projectId,
        string responsibleEngineer,
        string changeTicket,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        string authorityProcedure,
        string rollbackPlan,
        string actor,
        CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        if (project.State != MigrationProjectState.Shadow)
            throw new InvalidOperationException("A cutover plan can be created only while the migration project is in Shadow state.");

        var existing = await repository.GetLatestForProjectAsync(projectId, ct);
        if (existing is not null && !IsTerminal(existing.State))
            throw new InvalidOperationException($"Migration project already has an active cutover plan in state {existing.State}.");
        if (existing?.State == CutoverState.Accepted)
            throw new InvalidOperationException("Migration project already has an accepted cutover.");

        var now = timeProvider.GetUtcNow();
        ValidatePlanFields(responsibleEngineer, changeTicket, windowStartUtc, windowEndUtc, authorityProcedure, rollbackPlan, now);
        var parity = await migrations.GetParityReportAsync(projectId, ct);
        var plan = new CutoverPlan
        {
            MigrationProjectId = projectId,
            State = CutoverState.Draft,
            ResponsibleEngineer = responsibleEngineer.Trim(),
            ChangeTicket = changeTicket.Trim(),
            PlannedWindowStartUtc = windowStartUtc.ToUniversalTime(),
            PlannedWindowEndUtc = windowEndUtc.ToUniversalTime(),
            ExternalAuthorityTransferProcedure = NormalizeRequired(authorityProcedure, "External authority-transfer procedure", 20, 4000),
            RollbackPlan = NormalizeRequired(rollbackPlan, "Rollback plan", 20, 4000),
            LatestEvidence = CutoverEvidenceSnapshot.FromParity(parity),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        plan.Checklist = DefaultChecklist(plan.Id);
        var created = await repository.CreateAsync(plan, ct);
        await EventAsync(created, actor, "Created", CutoverState.Draft, CutoverState.Draft,
            $"Cutover plan created for window {created.PlannedWindowStartUtc:O}..{created.PlannedWindowEndUtc:O}.", ct);
        return created;
    }

    public async Task<CutoverPlan> QualifyShadowAsync(string projectId, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State is not (CutoverState.Draft or CutoverState.ShadowQualified))
            throw InvalidTransition(plan.State, "shadow qualification");
        await RequireProjectStillShadowAsync(projectId, ct);

        var parity = await migrations.GetParityReportAsync(projectId, ct);
        if (!parity.MeetsCutoverGate)
            throw new InvalidOperationException(
                $"Shadow parity gate is not satisfied: coverage {parity.CoveragePercent:F3}%/{parity.RequiredCoveragePercent:F3}%, " +
                $"parity {parity.ParityPercent:F3}%/{parity.RequiredParityPercent:F3}%.");

        var from = plan.State;
        plan.LatestEvidence = CutoverEvidenceSnapshot.FromParity(parity);
        plan.State = CutoverState.ShadowQualified;
        plan.UpdatedAtUtc = timeProvider.GetUtcNow();
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "ShadowQualified", from, plan.State,
            EvidenceDetail(plan.LatestEvidence), ct);
        return plan;
    }

    public async Task<CutoverPlan> SetChecklistAsync(
        string projectId,
        string itemId,
        bool completed,
        string? note,
        string actor,
        CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        var item = plan.Checklist.FirstOrDefault(x => string.Equals(x.Id, itemId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"Cutover checklist item '{itemId}' was not found.");

        if (item.Phase == CutoverChecklistPhase.PreCutover
            && plan.State is not (CutoverState.Draft or CutoverState.ShadowQualified or CutoverState.ReadyForApproval))
            throw new InvalidOperationException("Pre-cutover checklist is frozen after approval.");
        if (item.Phase == CutoverChecklistPhase.PostCutover
            && plan.State != CutoverState.PostCutoverValidation)
            throw new InvalidOperationException("Post-cutover checklist can be changed only during PostCutoverValidation.");

        item.Completed = completed;
        item.CompletedBy = completed ? NormalizeActor(actor) : null;
        item.CompletedAtUtc = completed ? timeProvider.GetUtcNow() : null;
        item.Note = NormalizeOptional(note, 1000);
        await repository.SaveChecklistAsync(item, ct);
        plan = (await repository.GetAsync(plan.Id, ct))!;
        await EventAsync(plan, actor, completed ? "ChecklistCompleted" : "ChecklistReopened", plan.State, plan.State,
            $"{item.Phase}:{item.Id} — {item.Title}" + (string.IsNullOrWhiteSpace(item.Note) ? string.Empty : $"; note={item.Note}"), ct);
        return plan;
    }

    public async Task<CutoverPlan> MarkReadyForApprovalAsync(string projectId, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State != CutoverState.ShadowQualified)
            throw InvalidTransition(plan.State, "ready-for-approval");
        await RequireProjectStillShadowAsync(projectId, ct);
        RequireChecklist(plan, CutoverChecklistPhase.PreCutover);
        ValidateWindowStillUsable(plan);

        var parity = await migrations.GetParityReportAsync(projectId, ct);
        if (!parity.MeetsCutoverGate)
            throw new InvalidOperationException("Shadow parity regressed before approval readiness. Re-qualify after resolving divergence/staleness.");

        var from = plan.State;
        plan.LatestEvidence = CutoverEvidenceSnapshot.FromParity(parity);
        plan.State = CutoverState.ReadyForApproval;
        plan.UpdatedAtUtc = timeProvider.GetUtcNow();
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "ReadyForApproval", from, plan.State, EvidenceDetail(plan.LatestEvidence), ct);
        return plan;
    }

    public async Task<CutoverPlan> ApproveAsync(string projectId, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State != CutoverState.ReadyForApproval)
            throw InvalidTransition(plan.State, "approval");
        await RequireProjectStillShadowAsync(projectId, ct);
        RequireChecklist(plan, CutoverChecklistPhase.PreCutover);
        ValidateWindowStillUsable(plan);

        var parity = await migrations.GetParityReportAsync(projectId, ct);
        if (!parity.MeetsCutoverGate)
            throw new InvalidOperationException("Shadow parity gate no longer passes. Approval is blocked until the project is re-qualified.");

        var from = plan.State;
        var now = timeProvider.GetUtcNow();
        plan.LatestEvidence = CutoverEvidenceSnapshot.FromParity(parity);
        plan.ApprovalEvidence = CutoverEvidenceSnapshot.FromParity(parity);
        plan.ApprovedBy = NormalizeActor(actor);
        plan.ApprovedAtUtc = now;
        plan.State = CutoverState.Approved;
        plan.UpdatedAtUtc = now;
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "Approved", from, plan.State,
            "Approval evidence frozen. " + EvidenceDetail(plan.ApprovalEvidence), ct);
        return plan;
    }

    public async Task<CutoverPlan> StartAsync(string projectId, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State != CutoverState.Approved)
            throw InvalidTransition(plan.State, "cutover start");
        await RequireProjectStillShadowAsync(projectId, ct);
        RequireChecklist(plan, CutoverChecklistPhase.PreCutover);

        var now = timeProvider.GetUtcNow();
        if (now < plan.PlannedWindowStartUtc || now > plan.PlannedWindowEndUtc)
            throw new InvalidOperationException(
                $"Current UTC time {now:O} is outside approved cutover window {plan.PlannedWindowStartUtc:O}..{plan.PlannedWindowEndUtc:O}.");

        var parity = await migrations.GetParityReportAsync(projectId, ct);
        if (!parity.MeetsCutoverGate)
            throw new InvalidOperationException("Shadow parity gate failed at cutover start. Keep the incumbent SCADA authoritative and resolve the discrepancy.");

        var from = plan.State;
        plan.LatestEvidence = CutoverEvidenceSnapshot.FromParity(parity);
        plan.StartedBy = NormalizeActor(actor);
        plan.StartedAtUtc = now;
        plan.State = CutoverState.CutoverInProgress;
        plan.UpdatedAtUtc = now;
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "CutoverStarted", from, plan.State,
            "External field authority-transfer procedure may now be executed. EdgeGateway did not issue a control-authority command. " +
            EvidenceDetail(plan.LatestEvidence), ct);
        return plan;
    }

    public async Task<CutoverPlan> ConfirmExternalAuthorityTransferAsync(
        string projectId,
        string confirmationNote,
        string actor,
        CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State != CutoverState.CutoverInProgress)
            throw InvalidTransition(plan.State, "external authority-transfer confirmation");

        var now = timeProvider.GetUtcNow();
        var from = plan.State;
        plan.AuthorityTransferConfirmedBy = NormalizeActor(actor);
        plan.AuthorityTransferConfirmedAtUtc = now;
        plan.AuthorityTransferNote = NormalizeRequired(confirmationNote, "Authority-transfer confirmation note", 10, 2000);
        plan.State = CutoverState.PostCutoverValidation;
        plan.UpdatedAtUtc = now;
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "ExternalAuthorityTransferConfirmed", from, plan.State,
            "Engineer confirmed completion of the external field procedure; no PLC/control transfer command was issued by EdgeGateway. " + plan.AuthorityTransferNote, ct);
        return plan;
    }

    public async Task<CutoverPlan> AcceptAsync(string projectId, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State != CutoverState.PostCutoverValidation)
            throw InvalidTransition(plan.State, "acceptance");
        RequireChecklist(plan, CutoverChecklistPhase.PostCutover);
        if (plan.AuthorityTransferConfirmedAtUtc is null)
            throw new InvalidOperationException("External authority-transfer completion has not been confirmed.");

        var from = plan.State;
        var now = timeProvider.GetUtcNow();
        plan.AcceptedBy = NormalizeActor(actor);
        plan.AcceptedAtUtc = now;
        plan.State = CutoverState.Accepted;
        plan.UpdatedAtUtc = now;
        plan = await repository.SaveAsync(plan, ct);

        var project = await RequireProjectAsync(projectId, ct);
        project.State = MigrationProjectState.Approved;
        project.UpdatedAt = now;
        await migrationRepository.UpdateProjectAsync(project, ct);

        await EventAsync(plan, actor, "Accepted", from, plan.State,
            "Post-cutover checklist accepted. Migration project marked Approved; incumbent reference ingestion is no longer part of normal operation.", ct);
        return plan;
    }

    public async Task<CutoverPlan> RollbackAsync(
        string projectId,
        string reason,
        string actor,
        CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State is not (CutoverState.CutoverInProgress or CutoverState.PostCutoverValidation or CutoverState.Accepted))
            throw InvalidTransition(plan.State, "rollback confirmation");

        var normalizedReason = NormalizeRequired(reason, "Rollback reason", 10, 2000);
        var from = plan.State;
        var now = timeProvider.GetUtcNow();
        plan.RolledBackBy = NormalizeActor(actor);
        plan.RolledBackAtUtc = now;
        plan.RollbackReason = normalizedReason;
        plan.State = CutoverState.RolledBack;
        plan.UpdatedAtUtc = now;
        plan = await repository.SaveAsync(plan, ct);

        var project = await RequireProjectAsync(projectId, ct);
        if (project.State != MigrationProjectState.Archived)
        {
            project.State = MigrationProjectState.Shadow;
            project.UpdatedAt = now;
            await migrationRepository.UpdateProjectAsync(project, ct);
        }

        await EventAsync(plan, actor, "RolledBack", from, plan.State,
            "Engineer confirmed execution of the external rollback plan. EdgeGateway did not issue a control-authority rollback command. Reason: " + normalizedReason, ct);
        return plan;
    }

    public async Task<CutoverPlan> CancelAsync(string projectId, string reason, string actor, CancellationToken ct = default)
    {
        var plan = await RequireCutoverAsync(projectId, ct);
        if (plan.State is not (CutoverState.Draft or CutoverState.ShadowQualified or CutoverState.ReadyForApproval or CutoverState.Approved))
            throw InvalidTransition(plan.State, "cancellation");
        var from = plan.State;
        plan.State = CutoverState.Cancelled;
        plan.UpdatedAtUtc = timeProvider.GetUtcNow();
        plan = await repository.SaveAsync(plan, ct);
        await EventAsync(plan, actor, "Cancelled", from, plan.State,
            NormalizeRequired(reason, "Cancellation reason", 5, 1000), ct);
        return plan;
    }

    private async Task<MigrationProject> RequireProjectAsync(string projectId, CancellationToken ct) =>
        await migrationRepository.GetProjectAsync(projectId, ct)
        ?? throw new KeyNotFoundException($"Migration project '{projectId}' was not found.");

    private async Task RequireProjectStillShadowAsync(string projectId, CancellationToken ct)
    {
        var project = await RequireProjectAsync(projectId, ct);
        if (project.State != MigrationProjectState.Shadow)
            throw new InvalidOperationException($"Migration project must remain in Shadow state until cutover acceptance; current state is {project.State}.");
    }

    private async Task<CutoverPlan> RequireCutoverAsync(string projectId, CancellationToken ct) =>
        await repository.GetLatestForProjectAsync(projectId, ct)
        ?? throw new KeyNotFoundException($"Migration project '{projectId}' has no cutover plan.");

    private async Task EventAsync(
        CutoverPlan plan,
        string actor,
        string action,
        CutoverState from,
        CutoverState to,
        string detail,
        CancellationToken ct)
    {
        await repository.AppendEventAsync(new CutoverEvent
        {
            CutoverId = plan.Id,
            AtUtc = timeProvider.GetUtcNow(),
            Actor = NormalizeActor(actor),
            Action = action,
            FromState = from.ToString(),
            ToState = to.ToString(),
            Detail = detail,
        }, ct);
    }

    private void ValidateWindowStillUsable(CutoverPlan plan)
    {
        if (plan.PlannedWindowEndUtc <= timeProvider.GetUtcNow())
            throw new InvalidOperationException("Planned cutover window has expired. Cancel this plan and create a new controlled window.");
    }

    private static void RequireChecklist(CutoverPlan plan, CutoverChecklistPhase phase)
    {
        var missing = plan.Checklist
            .Where(x => x.Phase == phase && x.Required && !x.Completed)
            .Select(x => x.Title)
            .ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"{phase} checklist is incomplete: {string.Join("; ", missing)}.");
    }

    private static void ValidatePlanFields(
        string engineer,
        string ticket,
        DateTimeOffset start,
        DateTimeOffset end,
        string procedure,
        string rollback,
        DateTimeOffset now)
    {
        _ = NormalizeRequired(engineer, "Responsible engineer", 2, 200);
        _ = NormalizeRequired(ticket, "Change ticket", 2, 200);
        _ = NormalizeRequired(procedure, "External authority-transfer procedure", 20, 4000);
        _ = NormalizeRequired(rollback, "Rollback plan", 20, 4000);
        if (start == default || end == default || end <= start)
            throw new ArgumentException("Cutover window end must be after its start.");
        if (end <= now)
            throw new ArgumentException("Cutover window must end in the future.");
        if (end - start > TimeSpan.FromHours(24))
            throw new ArgumentException("One cutover window may not exceed 24 hours.");
    }

    private static string EvidenceDetail(CutoverEvidenceSnapshot? evidence) => evidence is null
        ? "No parity evidence captured."
        : $"Parity evidence: {evidence.PassingCount}/{evidence.ComparableCount} comparable mappings passing, " +
          $"coverage={evidence.CoveragePercent:F3}%, parity={evidence.ParityPercent:F3}%, captured={evidence.CapturedAtUtc:O}.";

    private static InvalidOperationException InvalidTransition(CutoverState state, string action) =>
        new($"Cutover in state {state} cannot perform {action}.");

    private static bool IsTerminal(CutoverState state) =>
        state is CutoverState.Accepted or CutoverState.RolledBack or CutoverState.Cancelled;

    private static string NormalizeActor(string actor) =>
        NormalizeRequired(actor, "Actor", 1, 200);

    private static string NormalizeRequired(string? value, string name, int min, int max)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length < min) throw new ArgumentException($"{name} must contain at least {min} characters.");
        if (normalized.Length > max) throw new ArgumentException($"{name} may not exceed {max} characters.");
        return normalized;
    }

    private static string? NormalizeOptional(string? value, int max)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length > max) throw new ArgumentException($"Note may not exceed {max} characters.");
        return normalized.Length == 0 ? null : normalized;
    }

    private static List<CutoverChecklistItem> DefaultChecklist(string cutoverId) =>
    [
        Item(cutoverId, "legacy-backup", CutoverChecklistPhase.PreCutover, "Incumbent SCADA backup/export and restore path verified."),
        Item(cutoverId, "edge-recovery", CutoverChecklistPhase.PreCutover, "EdgeGateway verified backup/recovery point prepared."),
        Item(cutoverId, "time-sync", CutoverChecklistPhase.PreCutover, "PLC, incumbent SCADA and EdgeGateway time synchronization checked."),
        Item(cutoverId, "network-path", CutoverChecklistPhase.PreCutover, "Production network routes, firewall rules and protocol paths verified."),
        Item(cutoverId, "operator-briefing", CutoverChecklistPhase.PreCutover, "Operators and maintenance staff briefed on cutover and fallback behavior."),
        Item(cutoverId, "authority-procedure", CutoverChecklistPhase.PreCutover, "External control-authority transfer procedure reviewed and assigned."),
        Item(cutoverId, "rollback-owner", CutoverChecklistPhase.PreCutover, "Rollback decision owner and execution path confirmed."),
        Item(cutoverId, "process-values", CutoverChecklistPhase.PostCutover, "Critical process values and qualities verified after field authority transfer."),
        Item(cutoverId, "alarm-path", CutoverChecklistPhase.PostCutover, "Alarm annunciation, acknowledgement and clearing behavior verified."),
        Item(cutoverId, "operator-runtime", CutoverChecklistPhase.PostCutover, "Operator HMI/process screens and essential controls verified."),
        Item(cutoverId, "historian-routes", CutoverChecklistPhase.PostCutover, "Historian collection and required northbound data routes verified."),
        Item(cutoverId, "maintenance-health", CutoverChecklistPhase.PostCutover, "No unresolved critical cutover-induced incident remains."),
    ];

    private static CutoverChecklistItem Item(
        string cutoverId,
        string id,
        CutoverChecklistPhase phase,
        string title) => new()
        {
            Id = id,
            CutoverId = cutoverId,
            Phase = phase,
            Title = title,
            Required = true,
        };
}
