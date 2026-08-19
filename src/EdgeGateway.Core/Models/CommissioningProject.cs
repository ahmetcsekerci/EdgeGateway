namespace EdgeGateway.Core.Models;

public enum CommissioningProjectState
{
    Draft,
    InProgress,
    ReadyForCutover,
    CutoverInProgress,
    Commissioned,
    Cancelled,
}

public enum CommissioningChecklistPhase
{
    Fat,
    Sat,
}

public enum CommissioningGateStatus
{
    Passed,
    Blocked,
    ManualPending,
    NotApplicable,
}

public sealed class CommissioningChecklistItem
{
    public string Id { get; set; } = string.Empty;
    public string ProjectId { get; set; } = string.Empty;
    public CommissioningChecklistPhase Phase { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool Required { get; set; } = true;
    public bool Completed { get; set; }
    public string? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string? Note { get; set; }
}

public sealed class CommissioningProject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string MigrationProjectId { get; set; } = string.Empty;
    public string ResponsibleEngineer { get; set; } = string.Empty;
    public string ChangeTicket { get; set; } = string.Empty;
    public CommissioningProjectState State { get; set; } = CommissioningProjectState.Draft;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CommissionedAtUtc { get; set; }
    public string? CommissionedBy { get; set; }
    public string? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public List<CommissioningChecklistItem> Checklist { get; set; } = [];
}

public sealed class CommissioningReadinessGate
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public CommissioningGateStatus Status { get; set; }
    public string Detail { get; set; } = string.Empty;
    public int EvidenceCount { get; set; }
    public string? TargetPath { get; set; }
}

public sealed class CommissioningReadinessReport
{
    public string ProjectId { get; set; } = string.Empty;
    public DateTimeOffset GeneratedAtUtc { get; set; }
    public CommissioningProjectState State { get; set; }
    public bool ReadyForCutover { get; set; }
    public bool Commissioned { get; set; }
    public List<string> Blockers { get; set; } = [];
    public List<CommissioningReadinessGate> Gates { get; set; } = [];
}

public sealed class CommissioningEvent
{
    public long Id { get; set; }
    public string ProjectId { get; set; } = string.Empty;
    public DateTimeOffset AtUtc { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}
