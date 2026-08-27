using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Migration;

public sealed class CommissioningOrchestrator(
    CommissioningRepository repository,
    IAdapterInstanceRepository adapters,
    ITagRepository tags,
    IIndustrialAssetRepository assets,
    IScadaEngineeringRepository scada,
    IScadaAlarmRepository alarms,
    IMigrationRepository migrations,
    BrownfieldMigrationService migrationService,
    CutoverRepository cutovers,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<CommissioningProject>> ListAsync(CancellationToken ct = default) =>
        await repository.ListAsync(ct);

    public async Task<CommissioningProject?> GetAsync(string id, CancellationToken ct = default) =>
        await repository.GetAsync(id, ct);

    public async Task<IReadOnlyList<CommissioningEvent>> EventsAsync(string id, CancellationToken ct = default)
    {
        _ = await RequireProjectAsync(id, ct);
        return await repository.GetEventsAsync(id, ct);
    }

    public async Task<CommissioningProject> CreateAsync(
        string name,
        string siteId,
        string migrationProjectId,
        string responsibleEngineer,
        string changeTicket,
        string actor,
        CancellationToken ct = default)
    {
        var normalizedName = Required(name, "Project name", 3, 200);
        var normalizedSite = Required(siteId, "Site", 1, 200);
        var normalizedMigration = Required(migrationProjectId, "Migration project", 1, 200);
        var engineer = Required(responsibleEngineer, "Responsible engineer", 2, 200);
        var ticket = Required(changeTicket, "Change ticket", 2, 200);

        var sites = await assets.ListSitesAsync(ct);
        if (!sites.Any(x => string.Equals(x.Id, normalizedSite, StringComparison.Ordinal)))
            throw new KeyNotFoundException($"Site '{normalizedSite}' was not found.");
        var migration = await migrations.GetProjectAsync(normalizedMigration, ct)
            ?? throw new KeyNotFoundException($"Migration project '{normalizedMigration}' was not found.");
        if (migration.State == MigrationProjectState.Archived)
            throw new InvalidOperationException("Archived migration projects cannot be commissioned.");

        var existing = await repository.ListAsync(ct);
        if (existing.Any(x =>
                string.Equals(x.SiteId, normalizedSite, StringComparison.Ordinal)
                && x.State is not (CommissioningProjectState.Commissioned or CommissioningProjectState.Cancelled)))
            throw new InvalidOperationException("This site already has an active commissioning project.");

        var now = timeProvider.GetUtcNow();
        var project = new CommissioningProject
        {
            Name = normalizedName,
            SiteId = normalizedSite,
            MigrationProjectId = normalizedMigration,
            ResponsibleEngineer = engineer,
            ChangeTicket = ticket,
            State = CommissioningProjectState.InProgress,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        project.Checklist = DefaultChecklist(project.Id);
        project = await repository.CreateAsync(project, ct);
        await EventAsync(project.Id, actor, "Created",
            $"Commissioning project linked site '{project.SiteId}' to migration '{project.MigrationProjectId}'.", ct);
        return project;
    }

    public async Task<CommissioningProject> SetChecklistAsync(
        string id,
        string itemId,
        bool completed,
        string? note,
        string actor,
        CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(id, ct);
        EnsureMutable(project);
        var item = project.Checklist.FirstOrDefault(x => string.Equals(x.Id, itemId, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"Commissioning checklist item '{itemId}' was not found.");
        item.Completed = completed;
        item.CompletedBy = completed ? Required(actor, "Actor", 1, 200) : null;
        item.CompletedAtUtc = completed ? timeProvider.GetUtcNow() : null;
        item.Note = Optional(note, 1000);
        await repository.SaveChecklistAsync(item, ct);
        await EventAsync(project.Id, actor, completed ? "ChecklistCompleted" : "ChecklistReopened",
            $"{item.Phase}:{item.Id} — {item.Title}" + (item.Note is null ? string.Empty : $"; note={item.Note}"), ct);
        return (await repository.GetAsync(project.Id, ct))!;
    }

    public async Task<CommissioningReadinessReport> EvaluateAsync(string id, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(id, ct);
        var gates = new List<CommissioningReadinessGate>();

        var allSites = await assets.ListSitesAsync(ct);
        var site = allSites.FirstOrDefault(x => string.Equals(x.Id, project.SiteId, StringComparison.Ordinal));
        var allAssets = await assets.ListAssetsAsync(ct: ct);
        var siteAssets = allAssets.Where(x => string.Equals(x.SiteId, project.SiteId, StringComparison.Ordinal)).ToList();
        var assetIds = siteAssets.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var allDevices = await assets.ListDevicesAsync(ct: ct);
        var siteDevices = allDevices.Where(x => !string.IsNullOrWhiteSpace(x.AssetId) && assetIds.Contains(x.AssetId!)).ToList();
        var deviceIds = siteDevices.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var allTags = await tags.GetAllAsync(ct);
        var siteTags = allTags.Where(x =>
            (!string.IsNullOrWhiteSpace(x.AssetId) && assetIds.Contains(x.AssetId!))
            || (!string.IsNullOrWhiteSpace(x.DeviceId) && deviceIds.Contains(x.DeviceId!))).ToList();
        var enabledSiteTags = siteTags.Where(x => x.Enabled).ToList();
        var siteTagIds = siteTags.Select(x => x.TagId).ToHashSet(StringComparer.Ordinal);
        var allConnections = await adapters.GetAllAsync(ct);
        var connectionById = allConnections.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var referencedConnectionIds = siteDevices
            .Select(x => x.AdapterInstanceId)
            .Concat(siteTags.Select(x => x.AdapterInstance))
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!)
            .ToHashSet(StringComparer.Ordinal);

        gates.Add(Gate(
            "site",
            "Site identity",
            site is not null,
            site is null ? $"Site '{project.SiteId}' is missing." : $"Site '{site.Name}' is present.",
            site is null ? 0 : 1,
            "/app/engineering/assets"));

        var assetReady = siteAssets.Count > 0 && siteDevices.Count > 0;
        gates.Add(Gate(
            "asset-model",
            "Asset model",
            assetReady,
            assetReady
                ? $"{siteAssets.Count} assets and {siteDevices.Count} devices are assigned to the site."
                : "At least one site asset and one assigned industrial device are required.",
            siteAssets.Count + siteDevices.Count,
            "/app/engineering/assets"));

        var missingConnections = referencedConnectionIds.Where(id => !connectionById.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
        var disabledConnections = referencedConnectionIds
            .Where(id => connectionById.TryGetValue(id, out var connection) && !connection.Enabled)
            .Order(StringComparer.Ordinal).ToList();
        var connectivityReady = referencedConnectionIds.Count > 0 && missingConnections.Count == 0 && disabledConnections.Count == 0;
        gates.Add(Gate(
            "connectivity",
            "Connectivity engineering",
            connectivityReady,
            connectivityReady
                ? $"{referencedConnectionIds.Count} referenced connection(s) exist and are enabled."
                : BuildConnectivityBlocker(referencedConnectionIds.Count, missingConnections, disabledConnections),
            referencedConnectionIds.Count,
            "/app/engineering/connectivity"));

        var tagReady = enabledSiteTags.Count > 0 && enabledSiteTags.All(x =>
            (string.IsNullOrWhiteSpace(x.AssetId) || assetIds.Contains(x.AssetId!))
            && (string.IsNullOrWhiteSpace(x.DeviceId) || deviceIds.Contains(x.DeviceId!)));
        gates.Add(Gate(
            "tags",
            "Canonical tags",
            tagReady,
            tagReady
                ? $"{enabledSiteTags.Count} enabled site-bound tags are available."
                : "No enabled site-bound tags are available, or active bindings reference objects outside this site.",
            enabledSiteTags.Count,
            "/app/engineering/tags"));

        var screens = await scada.GetScreensAsync(ct);
        var publishedScreens = screens.Where(x => x.PublishedRevision.HasValue).ToList();
        gates.Add(Gate(
            "scada",
            "Published SCADA",
            publishedScreens.Count > 0,
            publishedScreens.Count > 0
                ? $"{publishedScreens.Count} Published process/dashboard screen(s) are available."
                : "At least one Published SCADA screen is required for operator runtime.",
            publishedScreens.Count,
            "/app/engineering/visualization"));

        var rules = await alarms.GetRulesAsync(ct);
        var relevantRules = rules.Where(x => x.IsEnabled && (
            (!string.IsNullOrWhiteSpace(x.TagId) && siteTagIds.Contains(x.TagId))
            || (!string.IsNullOrWhiteSpace(x.AssetId) && assetIds.Contains(x.AssetId!)))).ToList();
        gates.Add(Gate(
            "alarms",
            "Alarm engineering",
            relevantRules.Count > 0,
            relevantRules.Count > 0
                ? $"{relevantRules.Count} enabled site-relevant alarm rule(s) are configured."
                : "No enabled alarm rule is bound to this site's tags/assets.",
            relevantRules.Count,
            "/app/operations/alarms"));

        var recoveryItem = project.Checklist.FirstOrDefault(x => x.Id == "fat-recovery");
        gates.Add(new CommissioningReadinessGate
        {
            Key = "recovery",
            Title = "Recovery evidence",
            Status = recoveryItem?.Completed == true ? CommissioningGateStatus.Passed : CommissioningGateStatus.ManualPending,
            Detail = recoveryItem?.Completed == true
                ? $"Verified recovery drill recorded by {recoveryItem.CompletedBy}."
                : "A verified backup/restore drill must be recorded in FAT before cutover readiness.",
            EvidenceCount = recoveryItem?.Completed == true ? 1 : 0,
            TargetPath = "/app/system/recovery",
        });

        var migration = await migrations.GetProjectAsync(project.MigrationProjectId, ct);
        if (migration is null)
        {
            gates.Add(Blocked("shadow", "Shadow validation", "Linked migration project is missing.", "/app/engineering/migrations"));
        }
        else if (migration.State == MigrationProjectState.Approved)
        {
            gates.Add(Passed("shadow", "Shadow validation", "Migration is already accepted/Approved.", 1, "/app/engineering/migrations"));
        }
        else if (migration.State == MigrationProjectState.Shadow)
        {
            var parity = await migrationService.GetParityReportAsync(project.MigrationProjectId, ct);
            gates.Add(Gate(
                "shadow",
                "Shadow validation",
                parity.MeetsCutoverGate,
                parity.MeetsCutoverGate
                    ? $"Coverage {parity.CoveragePercent:F2}% and parity {parity.ParityPercent:F2}% satisfy the migration gate."
                    : $"Shadow gate blocked: coverage {parity.CoveragePercent:F2}%/{parity.RequiredCoveragePercent:F2}%, parity {parity.ParityPercent:F2}%/{parity.RequiredParityPercent:F2}%.",
                parity.ComparableCount,
                "/app/engineering/migrations"));
        }
        else
        {
            gates.Add(Blocked("shadow", "Shadow validation", $"Migration project state is {migration.State}; Shadow or Approved is required.", "/app/engineering/migrations"));
        }

        AddChecklistGate(gates, project, CommissioningChecklistPhase.Fat, "fat", "Factory acceptance (FAT)");
        AddChecklistGate(gates, project, CommissioningChecklistPhase.Sat, "sat", "Site acceptance (SAT)");

        var cutover = await cutovers.GetLatestForProjectAsync(project.MigrationProjectId, ct);
        var cutoverReady = cutover is not null && cutover.State is
            CutoverState.ReadyForApproval or CutoverState.Approved or CutoverState.CutoverInProgress or
            CutoverState.PostCutoverValidation or CutoverState.Accepted;
        gates.Add(Gate(
            "cutover",
            "Controlled cutover",
            cutoverReady,
            cutover is null
                ? "No cutover plan exists yet."
                : cutoverReady
                    ? $"Cutover plan is in state {cutover.State}."
                    : $"Cutover plan state {cutover.State} is not ready for transition.",
            cutover is null ? 0 : 1,
            "/app/engineering/cutover"));

        var blockers = gates
            .Where(x => x.Status is CommissioningGateStatus.Blocked or CommissioningGateStatus.ManualPending)
            .Select(x => $"{x.Title}: {x.Detail}")
            .ToList();
        var accepted = cutover?.State == CutoverState.Accepted;
        var state = project.State == CommissioningProjectState.Cancelled
            ? CommissioningProjectState.Cancelled
            : accepted
                ? CommissioningProjectState.Commissioned
                : cutover?.State is CutoverState.CutoverInProgress or CutoverState.PostCutoverValidation
                    ? CommissioningProjectState.CutoverInProgress
                    : blockers.Count == 0
                        ? CommissioningProjectState.ReadyForCutover
                        : CommissioningProjectState.InProgress;

        return new CommissioningReadinessReport
        {
            ProjectId = project.Id,
            GeneratedAtUtc = timeProvider.GetUtcNow(),
            State = state,
            ReadyForCutover = state is CommissioningProjectState.ReadyForCutover or CommissioningProjectState.CutoverInProgress or CommissioningProjectState.Commissioned,
            Commissioned = state == CommissioningProjectState.Commissioned,
            Blockers = blockers,
            Gates = gates,
        };
    }

    public async Task<CommissioningProject> RefreshStateAsync(string id, string actor, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(id, ct);
        if (project.State == CommissioningProjectState.Cancelled) return project;
        var report = await EvaluateAsync(id, ct);
        if (project.State == report.State) return project;

        var previous = project.State;
        project.State = report.State;
        project.UpdatedAtUtc = timeProvider.GetUtcNow();
        if (report.State == CommissioningProjectState.Commissioned && project.CommissionedAtUtc is null)
        {
            var cutover = await cutovers.GetLatestForProjectAsync(project.MigrationProjectId, ct);
            project.CommissionedAtUtc = cutover?.AcceptedAtUtc ?? project.UpdatedAtUtc;
            project.CommissionedBy = cutover?.AcceptedBy ?? Required(actor, "Actor", 1, 200);
        }
        project = await repository.SaveAsync(project, ct);
        await EventAsync(project.Id, actor, "StateRefreshed", $"{previous} → {project.State}", ct);
        return project;
    }

    public async Task<CommissioningProject> CancelAsync(string id, string reason, string actor, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(id, ct);
        if (project.State is CommissioningProjectState.Commissioned or CommissioningProjectState.Cancelled)
            throw new InvalidOperationException($"Commissioning project in state {project.State} cannot be cancelled.");
        var now = timeProvider.GetUtcNow();
        project.State = CommissioningProjectState.Cancelled;
        project.CancelledBy = Required(actor, "Actor", 1, 200);
        project.CancelledAtUtc = now;
        var cancellationReason = Required(reason, "Cancellation reason", 5, 1000);
        project.CancellationReason = cancellationReason;
        project.UpdatedAtUtc = now;
        project = await repository.SaveAsync(project, ct);
        await EventAsync(project.Id, actor, "Cancelled", cancellationReason, ct);
        return project;
    }

    private async Task<CommissioningProject> RequireProjectAsync(string id, CancellationToken ct) =>
        await repository.GetAsync(id, ct)
        ?? throw new KeyNotFoundException($"Commissioning project '{id}' was not found.");

    private static void EnsureMutable(CommissioningProject project)
    {
        if (project.State is CommissioningProjectState.Commissioned or CommissioningProjectState.Cancelled)
            throw new InvalidOperationException($"Commissioning project in state {project.State} is immutable.");
    }

    private async Task EventAsync(string projectId, string actor, string action, string detail, CancellationToken ct) =>
        await repository.AppendEventAsync(new CommissioningEvent
        {
            ProjectId = projectId,
            AtUtc = timeProvider.GetUtcNow(),
            Actor = Required(actor, "Actor", 1, 200),
            Action = action,
            Detail = detail,
        }, ct);

    private static CommissioningReadinessGate Gate(
        string key,
        string title,
        bool passed,
        string detail,
        int evidenceCount,
        string targetPath) => passed
        ? Passed(key, title, detail, evidenceCount, targetPath)
        : Blocked(key, title, detail, targetPath, evidenceCount);

    private static CommissioningReadinessGate Passed(
        string key,
        string title,
        string detail,
        int evidenceCount,
        string targetPath) => new()
    {
        Key = key,
        Title = title,
        Status = CommissioningGateStatus.Passed,
        Detail = detail,
        EvidenceCount = evidenceCount,
        TargetPath = targetPath,
    };

    private static CommissioningReadinessGate Blocked(
        string key,
        string title,
        string detail,
        string targetPath,
        int evidenceCount = 0) => new()
    {
        Key = key,
        Title = title,
        Status = CommissioningGateStatus.Blocked,
        Detail = detail,
        EvidenceCount = evidenceCount,
        TargetPath = targetPath,
    };

    private static void AddChecklistGate(
        List<CommissioningReadinessGate> gates,
        CommissioningProject project,
        CommissioningChecklistPhase phase,
        string key,
        string title)
    {
        var items = project.Checklist.Where(x => x.Phase == phase && x.Required).ToList();
        var completed = items.Count(x => x.Completed);
        gates.Add(new CommissioningReadinessGate
        {
            Key = key,
            Title = title,
            Status = items.Count > 0 && completed == items.Count
                ? CommissioningGateStatus.Passed
                : CommissioningGateStatus.ManualPending,
            Detail = items.Count > 0 && completed == items.Count
                ? $"All {items.Count} required {phase.ToString().ToUpperInvariant()} checks are recorded."
                : $"{completed}/{items.Count} required {phase.ToString().ToUpperInvariant()} checks are recorded.",
            EvidenceCount = completed,
        });
    }

    private static string BuildConnectivityBlocker(
        int referencedCount,
        IReadOnlyList<string> missing,
        IReadOnlyList<string> disabled)
    {
        var parts = new List<string>();
        if (referencedCount == 0) parts.Add("No site device/tag references a configured Connection.");
        if (missing.Count > 0) parts.Add("Missing Connections: " + string.Join(", ", missing) + ".");
        if (disabled.Count > 0) parts.Add("Disabled Connections: " + string.Join(", ", disabled) + ".");
        return string.Join(" ", parts);
    }

    private static string Required(string? value, string name, int min, int max)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length < min) throw new ArgumentException($"{name} must contain at least {min} characters.");
        if (normalized.Length > max) throw new ArgumentException($"{name} may not exceed {max} characters.");
        return normalized;
    }

    private static string? Optional(string? value, int max)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length > max) throw new ArgumentException($"Note may not exceed {max} characters.");
        return normalized.Length == 0 ? null : normalized;
    }

    private static List<CommissioningChecklistItem> DefaultChecklist(string projectId) =>
    [
        Item(projectId, "fat-protocol", CommissioningChecklistPhase.Fat, "Southbound protocol communication tested against representative PLC/device paths."),
        Item(projectId, "fat-reconnect", CommissioningChecklistPhase.Fat, "Connection loss/reconnect behavior observed without blocking local management plane."),
        Item(projectId, "fat-tag-quality", CommissioningChecklistPhase.Fat, "Representative tag values, scaling, engineering units and quality semantics checked."),
        Item(projectId, "fat-alarm", CommissioningChecklistPhase.Fat, "Alarm activation, acknowledgement, clear and suppression behavior checked."),
        Item(projectId, "fat-scada", CommissioningChecklistPhase.Fat, "Published operator screens and essential supervised controls checked."),
        Item(projectId, "fat-historian", CommissioningChecklistPhase.Fat, "Historian collection and required northbound routes checked."),
        Item(projectId, "fat-recovery", CommissioningChecklistPhase.Fat, "Verified EdgeGateway backup was restored and the expected configuration/data state recovered."),
        Item(projectId, "sat-network", CommissioningChecklistPhase.Sat, "Production VLAN/firewall/routes and time synchronization validated on site."),
        Item(projectId, "sat-process", CommissioningChecklistPhase.Sat, "Representative live process values checked against field/legacy references."),
        Item(projectId, "sat-operator", CommissioningChecklistPhase.Sat, "Operators completed process-screen, alarm and normal navigation acceptance checks."),
        Item(projectId, "sat-maintenance", CommissioningChecklistPhase.Sat, "Maintenance staff checked incident/work-order and diagnostics workflows."),
        Item(projectId, "sat-failure", CommissioningChecklistPhase.Sat, "PLC/network/gateway restart recovery behavior observed within the agreed site procedure."),
        Item(projectId, "sat-rollback", CommissioningChecklistPhase.Sat, "Cutover rollback owner, trigger criteria and incumbent-SCADA restoration procedure rehearsed/reviewed."),
    ];

    private static CommissioningChecklistItem Item(
        string projectId,
        string id,
        CommissioningChecklistPhase phase,
        string title) => new()
        {
            Id = id,
            ProjectId = projectId,
            Phase = phase,
            Title = title,
            Required = true,
        };
}
