using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Maintenance;

/// <summary>
/// Bakım iş emri iş mantığı. REST uç noktaları ve alarm değerlendiricisi (otomatik
/// tetik) bu servisi kullanır. Doğrulama ve alarm→iş-emri dönüşümü burada toplanır.
/// </summary>
public sealed class WorkOrderService
{
    private readonly IWorkOrderRepository _repo;
    private readonly ILogger<WorkOrderService> _logger;

    public WorkOrderService(IWorkOrderRepository repo, ILogger<WorkOrderService> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    public Task<List<WorkOrder>> ListAsync(
        string? status, string? priority, string? assignedTo, CancellationToken ct = default) =>
        _repo.GetAllAsync(status, priority, assignedTo, ct);

    public Task<WorkOrder?> GetAsync(string id, CancellationToken ct = default) =>
        _repo.GetByIdAsync(id, ct);

    /// <summary>Elle iş emri oluşturur. Geçersiz öncelik/durum düzeltilir.</summary>
    public Task<WorkOrder> CreateAsync(WorkOrder order, CancellationToken ct = default)
    {
        if (!WorkOrderPriorities.IsValid(order.Priority)) order.Priority = WorkOrderPriorities.Medium;
        if (!WorkOrderStatuses.IsValid(order.Status)) order.Status = WorkOrderStatuses.Open;
        return _repo.CreateAsync(order, ct);
    }

    public async Task<WorkOrder?> UpdateAsync(WorkOrder order, CancellationToken ct = default)
    {
        var existing = await _repo.GetByIdAsync(order.Id, ct);
        if (existing is null) return null;

        // Değiştirilebilir alanlar; oluşturulma/tetik bilgisi korunur.
        existing.Title = order.Title;
        existing.Description = order.Description;
        existing.Priority = WorkOrderPriorities.IsValid(order.Priority) ? order.Priority : existing.Priority;
        existing.Status = WorkOrderStatuses.IsValid(order.Status) ? order.Status : existing.Status;
        existing.AssignedToUserId = order.AssignedToUserId;
        existing.ResolutionNotes = order.ResolutionNotes;
        existing.DueDate = order.DueDate;

        return await _repo.UpdateAsync(existing, ct);
    }

    public Task<bool> DeleteAsync(string id, CancellationToken ct = default) =>
        _repo.DeleteAsync(id, ct);

    /// <summary>
    /// Tetiklenen bir alarm olayından otomatik yüksek öncelikli iş emri üretir.
    /// Kritik alarmlar Critical, diğerleri High önceliğe eşlenir.
    /// </summary>
    public async Task<WorkOrder> CreateFromAlarmAsync(ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        var priority = string.Equals(evt.Severity, AlarmSeverities.Critical, StringComparison.OrdinalIgnoreCase)
            ? WorkOrderPriorities.Critical
            : WorkOrderPriorities.High;

        var order = new WorkOrder
        {
            Title = $"[ALARM] {evt.RuleName}",
            Description =
                $"Otomatik oluşturuldu — '{evt.RuleName}' alarmı tetiklendi. " +
                $"Etiket: {evt.TagId}, ölçülen değer: {evt.ValueAtTrigger}, eşik: {evt.ThresholdValue} " +
                $"({evt.AlarmType}, {evt.Severity}).",
            Priority = priority,
            Status = WorkOrderStatuses.Open,
            TriggeredByAlarmId = evt.Id.ToString(),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var created = await _repo.CreateAsync(order, ct);
        _logger.LogInformation(
            "İş emri otomatik oluşturuldu: {Id} ({Priority}) — alarm #{AlarmId} '{Rule}'",
            created.Id, created.Priority, evt.Id, evt.RuleName);
        return created;
    }
}
