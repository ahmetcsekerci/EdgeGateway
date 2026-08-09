using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Maintenance;

/// <summary>Bir eylemi yapan aktör (denetim/bildirim için).</summary>
public readonly record struct ActorContext(string UserId, string Name, string Role)
{
    public static readonly ActorContext System = new("system", "System", "system");
}

/// <summary>Onay motoru ayarlarının salt-okunur görünümü (frontend için).</summary>
public sealed class ApprovalSettingsDto
{
    public bool Enabled { get; set; }
    public string Structure { get; set; } = "RoleBased";
    public List<string> ApprovalRoles { get; set; } = new();
}

/// <summary>
/// SignalR ile tüm bağlı oturumlara yayınlanan iş emri değişiklik olayı
/// ("WorkOrderChanged"). Diğer operatör/supervisor panoları Kanban kartlarını
/// gerçek zamanlı günceller.
/// </summary>
public sealed class WorkOrderChangeEvent
{
    public string Id { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public string? AssignedToUserId { get; set; }
    /// <summary>created | updated | approved | rejected | deleted</summary>
    public string Action { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
}

/// <summary>
/// Bakım iş emri iş mantığı: CRUD, zaman çizelgesi denetimi, bildirimler ve
/// yapılandırılabilir onay iş akışı. REST uç noktaları ve alarm değerlendiricisi
/// bu servisi kullanır.
/// </summary>
public sealed class WorkOrderService
{
    private readonly IWorkOrderRepository _repo;
    private readonly IWorkOrderHistoryRepository _history;
    private readonly INotificationRepository _notifications;
    private readonly IUserRepository _users;
    private readonly RuntimeConfig _config;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<WorkOrderService> _logger;

    public WorkOrderService(
        IWorkOrderRepository repo,
        IWorkOrderHistoryRepository history,
        INotificationRepository notifications,
        IUserRepository users,
        RuntimeConfig config,
        IHubContext<EdgeHub> hub,
        ILogger<WorkOrderService> logger)
    {
        _repo = repo;
        _history = history;
        _notifications = notifications;
        _users = users;
        _config = config;
        _hub = hub;
        _logger = logger;
    }

    // ---- onay ayarları -------------------------------------------------

    public ApprovalSettingsDto GetApprovalSettings() => new()
    {
        Enabled = _config.EnableWorkOrderApproval,
        Structure = _config.ApprovalStructure,
        ApprovalRoles = ParseRoles(_config.ApprovalRoles),
    };

    /// <summary>Verilen rol onaylamaya yetkili mi?</summary>
    public bool IsApprover(string? role)
    {
        if (!_config.EnableWorkOrderApproval) return false;
        var r = (role ?? string.Empty).ToLowerInvariant();
        if (string.Equals(_config.ApprovalStructure, "ManagerBased", StringComparison.OrdinalIgnoreCase))
        {
            return r == RbacRoleName.Admin;
        }
        return ParseRoles(_config.ApprovalRoles).Contains(r);
    }

    private static List<string> ParseRoles(string csv) =>
        (csv ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant())
            .ToList();

    // ---- sorgular ------------------------------------------------------

    public Task<List<WorkOrder>> ListAsync(
        string? status, string? priority, string? assignedTo, CancellationToken ct = default) =>
        _repo.GetAllAsync(status, priority, assignedTo, ct);

    public Task<WorkOrder?> GetAsync(string id, CancellationToken ct = default) =>
        _repo.GetByIdAsync(id, ct);

    public Task<List<WorkOrderHistory>> GetHistoryAsync(string id, CancellationToken ct = default) =>
        _history.GetForWorkOrderAsync(id, ct);

    // ---- oluşturma -----------------------------------------------------

    public async Task<WorkOrder> CreateAsync(WorkOrder order, ActorContext actor, CancellationToken ct = default)
    {
        if (!WorkOrderPriorities.IsValid(order.Priority)) order.Priority = WorkOrderPriorities.Medium;
        order.Status = WorkOrderStatuses.Open;

        var created = await _repo.CreateAsync(order, ct);

        await LogAsync(created.Id, actor, WorkOrderActions.Created,
            null, WorkOrderStatuses.Open, $"Created '{created.Title}'", ct);

        if (!string.IsNullOrWhiteSpace(created.AssignedToUserId))
        {
            await LogAsync(created.Id, actor, WorkOrderActions.Assigned,
                null, null, $"Assigned to {created.AssignedToUserId}", ct);
            await NotifyUserAsync(created.AssignedToUserId!, NotificationTypes.Assignment,
                "Work order assigned", $"You were assigned '{created.Title}'.", ct);
        }

        await BroadcastAsync(created, "created", actor, ct);
        return created;
    }

    /// <summary>
    /// Birleşik "aktif bilet" kontrolü: Verilen alarm kuralına bağlı, çözülmemiş
    /// (<c>status NOT IN ('Resolved','Closed')</c> ⇔ Open/InProgress/PendingApproval)
    /// bir iş emri varsa döndürür; yoksa <c>null</c>.
    ///
    /// Alarm değerlendirici bunu HEM yeni iş emri HEM de bildirim e-postası tetiklemeden
    /// önce çağırır: açık bir bilet varken ikisi de bastırılır (çift bastırma).
    /// </summary>
    public Task<WorkOrder?> FindActiveTicketByRuleAsync(string alarmRuleId, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(alarmRuleId)
            ? Task.FromResult<WorkOrder?>(null)
            : _repo.FindActiveByRuleIdAsync(alarmRuleId, ct);

    /// <summary>Tetiklenen alarmdan otomatik yüksek öncelikli iş emri (system aktörü).</summary>
    public async Task<WorkOrder> CreateFromAlarmAsync(ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        // ISA-18.2 titreşim bastırma (KATMAN 1): Bu alarm olayına bağlı hâlâ açık iş emri var mı?
        var alarmIdStr = evt.Id.ToString();
        var existingByAlarm = await _repo.FindActiveByAlarmIdAsync(alarmIdStr, ct);
        if (existingByAlarm is not null)
        {
            _logger.LogInformation(
                "İş emri otomatik oluşturma atlandı: Aktif bilet #{WoId} bu alarm olayına zaten bağlı " +
                "(kural: '{RuleName}', alarm #{AlarmId}).",
                existingByAlarm.Id, evt.RuleName, evt.Id);
            return existingByAlarm;
        }

        // ISA-18.2 titreşim bastırma (KATMAN 2): Aynı alarm kuralına bağlı açık iş emri var mı?
        if (!string.IsNullOrWhiteSpace(evt.RuleId))
        {
            var existingByRule = await _repo.FindActiveByRuleIdAsync(evt.RuleId, ct);
            if (existingByRule is not null)
            {
                _logger.LogInformation(
                    "İş emri otomatik oluşturma atlandı: Aktif bilet #{WoId} zaten '{RuleName}' " +
                    "kuralına bağlı (alarm kuralı: {RuleId}, alarm #{AlarmId}).",
                    existingByRule.Id, evt.RuleName, evt.RuleId, evt.Id);
                return existingByRule;
            }
        }

        var priority = string.Equals(evt.Severity, AlarmSeverities.Critical, StringComparison.OrdinalIgnoreCase)
            ? WorkOrderPriorities.Critical
            : WorkOrderPriorities.High;

        var order = await _repo.CreateAsync(new WorkOrder
        {
            Title = $"[ALARM] {evt.RuleName}",
            Description =
                $"Otomatik oluşturuldu — '{evt.RuleName}' alarmı tetiklendi. " +
                $"Etiket: {evt.TagId}, ölçülen değer: {evt.ValueAtTrigger}, eşik: {evt.ThresholdValue} " +
                $"({evt.AlarmType}, {evt.Severity}).",
            Priority = priority,
            Status = WorkOrderStatuses.Open,
            TriggeredByAlarmId = alarmIdStr,
            AlarmRuleId = evt.RuleId,
            CreatedAt = DateTimeOffset.UtcNow,
        }, ct);

        await LogAsync(order.Id, ActorContext.System, WorkOrderActions.Created,
            null, WorkOrderStatuses.Open, $"Auto-created from alarm #{evt.Id} (rule: {evt.RuleId})", ct);

        // Bakım personeline (supervisor + admin) bildirim gönder.
        await NotifyRolesAsync(new[] { RbacRoleName.Supervisor, RbacRoleName.Admin },
            NotificationTypes.Alarm, "Alarm work order created",
            $"'{order.Title}' ({priority}) was auto-created by an alarm.", ct);

        await BroadcastAsync(order, "created", ActorContext.System, ct);

        _logger.LogInformation(
            "İş emri otomatik oluşturuldu: {Id} ({Priority}) — alarm #{AlarmId}, kural: {RuleId}",
            order.Id, order.Priority, evt.Id, evt.RuleId);
        return order;
    }

    // ---- güncelleme (onay iş akışı dahil) ------------------------------

    public async Task<WorkOrder?> UpdateAsync(WorkOrder patch, ActorContext actor, CancellationToken ct = default)
    {
        var existing = await _repo.GetByIdAsync(patch.Id, ct);
        if (existing is null) return null;

        var fromStatus = existing.Status;
        var oldAssignee = existing.AssignedToUserId;
        var requestedStatus = WorkOrderStatuses.IsValid(patch.Status) ? patch.Status : existing.Status;

        // Onay motoru: Resolved/Closed'a geçiş PendingApproval'a yönlendirilir.
        var approvalRequested = false;
        var effectiveStatus = requestedStatus;
        if (_config.EnableWorkOrderApproval
            && (requestedStatus == WorkOrderStatuses.Resolved || requestedStatus == WorkOrderStatuses.Closed)
            && fromStatus != requestedStatus
            && fromStatus != WorkOrderStatuses.PendingApproval)
        {
            effectiveStatus = WorkOrderStatuses.PendingApproval;
            approvalRequested = true;
        }

        existing.Title = patch.Title;
        existing.Description = patch.Description;
        if (WorkOrderPriorities.IsValid(patch.Priority)) existing.Priority = patch.Priority;
        existing.AssignedToUserId = patch.AssignedToUserId;
        existing.ResolutionNotes = patch.ResolutionNotes;
        existing.DueDate = patch.DueDate;
        existing.Status = effectiveStatus;

        var updated = await _repo.UpdateAsync(existing, ct);
        if (updated is null) return null;

        // Atama değişikliği.
        if (!string.Equals(oldAssignee, updated.AssignedToUserId, StringComparison.OrdinalIgnoreCase))
        {
            await LogAsync(updated.Id, actor, WorkOrderActions.Assigned,
                null, null,
                string.IsNullOrWhiteSpace(updated.AssignedToUserId)
                    ? "Unassigned" : $"Assigned to {updated.AssignedToUserId}", ct);
            if (!string.IsNullOrWhiteSpace(updated.AssignedToUserId))
            {
                await NotifyUserAsync(updated.AssignedToUserId!, NotificationTypes.Assignment,
                    "Work order assigned", $"You were assigned '{updated.Title}'.", ct);
            }
        }

        // Durum değişikliği / onay talebi.
        if (approvalRequested)
        {
            await LogAsync(updated.Id, actor, WorkOrderActions.ApprovalRequested,
                fromStatus, requestedStatus,
                $"Requested transition to {requestedStatus}; awaiting approval", ct);
            await NotifyApproversAsync(NotificationTypes.Approval, "Work order needs approval",
                $"'{updated.Title}' is pending approval to {requestedStatus}.", ct);
        }
        else if (effectiveStatus != fromStatus)
        {
            await LogAsync(updated.Id, actor, WorkOrderActions.StatusChange,
                fromStatus, effectiveStatus, patch.ResolutionNotes, ct);
        }

        await BroadcastAsync(updated, approvalRequested ? "approval-requested" : "updated", actor, ct);
        return updated;
    }

    // ---- onay / ret ----------------------------------------------------

    public async Task<WorkOrder?> ApproveAsync(
        string id, ActorContext actor, string? notes, CancellationToken ct = default)
    {
        var existing = await _repo.GetByIdAsync(id, ct);
        if (existing is null) return null;
        if (existing.Status != WorkOrderStatuses.PendingApproval) return existing;

        // Talep edilen hedef durumu geçmişten çöz (Resolved/Closed); yoksa Resolved.
        var history = await _history.GetForWorkOrderAsync(id, ct);
        var target = history.LastOrDefault(h => h.Action == WorkOrderActions.ApprovalRequested)?.ToStatus
                     ?? WorkOrderStatuses.Resolved;

        existing.Status = target;
        if (!string.IsNullOrWhiteSpace(notes)) existing.ResolutionNotes = notes;
        var updated = await _repo.UpdateAsync(existing, ct);

        await LogAsync(id, actor, WorkOrderActions.Approved,
            WorkOrderStatuses.PendingApproval, target, notes, ct);
        if (!string.IsNullOrWhiteSpace(existing.AssignedToUserId))
        {
            await NotifyUserAsync(existing.AssignedToUserId!, NotificationTypes.Approval,
                "Work order approved", $"'{existing.Title}' was approved by {actor.Name}.", ct);
        }
        if (updated is not null) await BroadcastAsync(updated, "approved", actor, ct);
        return updated;
    }

    public async Task<WorkOrder?> RejectAsync(
        string id, ActorContext actor, string? notes, CancellationToken ct = default)
    {
        var existing = await _repo.GetByIdAsync(id, ct);
        if (existing is null) return null;
        if (existing.Status != WorkOrderStatuses.PendingApproval) return existing;

        existing.Status = WorkOrderStatuses.InProgress;
        var updated = await _repo.UpdateAsync(existing, ct);

        await LogAsync(id, actor, WorkOrderActions.Rejected,
            WorkOrderStatuses.PendingApproval, WorkOrderStatuses.InProgress, notes, ct);
        if (!string.IsNullOrWhiteSpace(existing.AssignedToUserId))
        {
            await NotifyUserAsync(existing.AssignedToUserId!, NotificationTypes.Approval,
                "Work order rejected", $"'{existing.Title}' was rejected by {actor.Name}.", ct);
        }
        if (updated is not null) await BroadcastAsync(updated, "rejected", actor, ct);
        return updated;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        var ok = await _repo.DeleteAsync(id, ct);
        if (ok) await BroadcastDeletedAsync(id, ct);
        return ok;
    }

    // ---- yardımcılar ---------------------------------------------------

    /// <summary>Tüm bağlı SignalR oturumlarına iş emri değişikliğini yayınlar.</summary>
    private Task BroadcastAsync(WorkOrder order, string action, ActorContext actor, CancellationToken ct) =>
        _hub.Clients.All.SendAsync("WorkOrderChanged", new WorkOrderChangeEvent
        {
            Id = order.Id,
            Status = order.Status,
            Title = order.Title,
            Priority = order.Priority,
            AssignedToUserId = order.AssignedToUserId,
            Action = action,
            ActorName = string.IsNullOrWhiteSpace(actor.Name) ? actor.UserId : actor.Name,
        }, ct);

    /// <summary>Silme yayını (yalnızca kimlik gerekir).</summary>
    private Task BroadcastDeletedAsync(string id, CancellationToken ct) =>
        _hub.Clients.All.SendAsync("WorkOrderChanged", new WorkOrderChangeEvent
        {
            Id = id,
            Action = "deleted",
        }, ct);

    private Task LogAsync(
        string woId, ActorContext actor, string action,
        string? from, string? to, string? comments, CancellationToken ct) =>
        _history.AddAsync(new WorkOrderHistory
        {
            WorkOrderId = woId,
            ActorUserId = actor.UserId,
            ActorName = string.IsNullOrWhiteSpace(actor.Name) ? actor.UserId : actor.Name,
            Action = action,
            FromStatus = from,
            ToStatus = to,
            Comments = comments,
            CreatedAt = DateTimeOffset.UtcNow,
        }, ct);

    private Task NotifyUserAsync(string userId, string type, string title, string message, CancellationToken ct) =>
        _notifications.AddAsync(new Notification
        {
            UserId = userId,
            Title = title,
            Message = message,
            Type = type,
            CreatedAt = DateTimeOffset.UtcNow,
        }, ct);

    private async Task NotifyRolesAsync(
        IEnumerable<string> roles, string type, string title, string message, CancellationToken ct)
    {
        var set = roles.Select(r => r.ToLowerInvariant()).ToHashSet();
        var users = await _users.GetAllAsync(ct);
        foreach (var u in users.Where(u => u.Enabled && set.Contains(u.Role.ToLowerInvariant())))
        {
            await NotifyUserAsync(u.Username, type, title, message, ct);
        }
    }

    private async Task NotifyApproversAsync(string type, string title, string message, CancellationToken ct)
    {
        var users = await _users.GetAllAsync(ct);
        foreach (var u in users.Where(u => u.Enabled && IsApprover(u.Role)))
        {
            await NotifyUserAsync(u.Username, type, title, message, ct);
        }
    }
}

/// <summary>RBAC rol adı sabitleri (Api katmanına bağımlılık olmadan).</summary>
internal static class RbacRoleName
{
    public const string Admin = "admin";
    public const string Supervisor = "supervisor";
}
