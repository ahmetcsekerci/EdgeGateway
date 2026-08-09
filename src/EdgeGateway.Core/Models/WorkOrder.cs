namespace EdgeGateway.Core.Models;

/// <summary>
/// Bakım iş emri (work order / ticket). Elle veya bir alarm tetiği tarafından
/// otomatik oluşturulur. <see cref="TriggeredByAlarmId"/> doluysa bağlı alarm
/// olayına referans verir.
/// </summary>
public sealed class WorkOrder
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>Low | Medium | High | Critical.</summary>
    public string Priority { get; set; } = WorkOrderPriorities.Medium;

    /// <summary>Open | InProgress | Resolved | Closed.</summary>
    public string Status { get; set; } = WorkOrderStatuses.Open;

    /// <summary>Atanan teknisyen (kullanıcı adı). Boşsa atanmamış.</summary>
    public string? AssignedToUserId { get; set; }

    /// <summary>Bu iş emrini doğuran alarm olayının kimliği (varsa).</summary>
    public string? TriggeredByAlarmId { get; set; }

    /// <summary>
    /// Bu iş emrini doğuran alarm kuralının kimliği.
    /// ISA-18.2: Aynı kuraldan birden fazla iş emri oluşmasını engellemek için kullanılır.
    /// </summary>
    public string? AlarmRuleId { get; set; }

    /// <summary>Çözüm/onarım notları (kapanışta doldurulur).</summary>
    public string? ResolutionNotes { get; set; }

    public DateTimeOffset? DueDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>İş emri öncelik sabitleri.</summary>
public static class WorkOrderPriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Low, Medium, High, Critical,
    };

    public static bool IsValid(string? value) => value is not null && All.Contains(value);
}

/// <summary>İş emri durum sabitleri (Kanban aşamaları).</summary>
public static class WorkOrderStatuses
{
    public const string Open = "Open";
    public const string InProgress = "InProgress";

    /// <summary>Onay motoru etkinken Resolved/Closed'a geçiş öncesi ara durum.</summary>
    public const string PendingApproval = "PendingApproval";

    public const string Resolved = "Resolved";
    public const string Closed = "Closed";

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Open, InProgress, PendingApproval, Resolved, Closed,
    };

    public static bool IsValid(string? value) => value is not null && All.Contains(value);
}

/// <summary>İş emri geçmişi/olay eylem sabitleri (zaman çizelgesi denetimi).</summary>
public static class WorkOrderActions
{
    public const string Created = "CREATED";
    public const string Assigned = "ASSIGNED";
    public const string StatusChange = "STATUS_CHANGE";
    public const string ApprovalRequested = "STATUS_CHANGE_REQUESTED";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
}
