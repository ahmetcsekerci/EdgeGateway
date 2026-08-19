namespace EdgeGateway.Core.Models;

public enum CutoverState
{
    Draft,
    ShadowQualified,
    ReadyForApproval,
    Approved,
    CutoverInProgress,
    PostCutoverValidation,
    Accepted,
    RolledBack,
    Cancelled,
}

public enum CutoverChecklistPhase
{
    PreCutover,
    PostCutover,
}

public sealed class CutoverEvidenceSnapshot
{
    public DateTimeOffset CapturedAtUtc { get; set; }
    public int MappingCount { get; set; }
    public int ComparableCount { get; set; }
    public int PassingCount { get; set; }
    public int DivergedCount { get; set; }
    public double CoveragePercent { get; set; }
    public double ParityPercent { get; set; }
    public double RequiredCoveragePercent { get; set; }
    public double RequiredParityPercent { get; set; }
    public bool MeetsCutoverGate { get; set; }

    public static CutoverEvidenceSnapshot FromParity(ShadowParityReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new CutoverEvidenceSnapshot
        {
            CapturedAtUtc = report.GeneratedAt,
            MappingCount = report.MappingCount,
            ComparableCount = report.ComparableCount,
            PassingCount = report.PassingCount,
            DivergedCount = report.DivergedCount,
            CoveragePercent = report.CoveragePercent,
            ParityPercent = report.ParityPercent,
            RequiredCoveragePercent = report.RequiredCoveragePercent,
            RequiredParityPercent = report.RequiredParityPercent,
            MeetsCutoverGate = report.MeetsCutoverGate,
        };
    }
}

public sealed class CutoverChecklistItem
{
    public string Id { get; set; } = string.Empty;
    public string CutoverId { get; set; } = string.Empty;
    public CutoverChecklistPhase Phase { get; set; }
    public string Title { get; set; } = string.Empty;
    public bool Required { get; set; } = true;
    public bool Completed { get; set; }
    public string? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Human-controlled brownfield cutover plan. It records evidence and approvals but
/// never transfers PLC/control authority itself. Control ownership changes remain an
/// external, reviewed field procedure and must be explicitly confirmed by an engineer.
/// </summary>
public sealed class CutoverPlan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string MigrationProjectId { get; set; } = string.Empty;
    public CutoverState State { get; set; } = CutoverState.Draft;
    public string ResponsibleEngineer { get; set; } = string.Empty;
    public string ChangeTicket { get; set; } = string.Empty;
    public DateTimeOffset PlannedWindowStartUtc { get; set; }
    public DateTimeOffset PlannedWindowEndUtc { get; set; }
    public string ExternalAuthorityTransferProcedure { get; set; } = string.Empty;
    public string RollbackPlan { get; set; } = string.Empty;
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? StartedBy { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public string? AuthorityTransferConfirmedBy { get; set; }
    public DateTimeOffset? AuthorityTransferConfirmedAtUtc { get; set; }
    public string? AuthorityTransferNote { get; set; }
    public string? AcceptedBy { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public string? RolledBackBy { get; set; }
    public DateTimeOffset? RolledBackAtUtc { get; set; }
    public string? RollbackReason { get; set; }
    public CutoverEvidenceSnapshot? LatestEvidence { get; set; }
    public CutoverEvidenceSnapshot? ApprovalEvidence { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<CutoverChecklistItem> Checklist { get; set; } = [];
}

public sealed class CutoverEvent
{
    public long Id { get; set; }
    public string CutoverId { get; set; } = string.Empty;
    public DateTimeOffset AtUtc { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string FromState { get; set; } = string.Empty;
    public string ToState { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
}
