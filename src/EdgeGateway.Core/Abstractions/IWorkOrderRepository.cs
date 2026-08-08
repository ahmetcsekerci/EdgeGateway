using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>Bakım iş emri (work order) deposu.</summary>
public interface IWorkOrderRepository
{
    /// <summary>İsteğe bağlı durum/öncelik/atanan filtreleriyle iş emirlerini listeler.</summary>
    Task<List<WorkOrder>> GetAllAsync(
        string? status = null,
        string? priority = null,
        string? assignedTo = null,
        CancellationToken ct = default);

    Task<WorkOrder?> GetByIdAsync(string id, CancellationToken ct = default);

    /// <summary>Yeni iş emri ekler (Id boşsa GUID üretilir) ve kaydı döner.</summary>
    Task<WorkOrder> CreateAsync(WorkOrder order, CancellationToken ct = default);

    /// <summary>Durum/atama/öncelik/notlar/son tarih alanlarını günceller.</summary>
    Task<WorkOrder?> UpdateAsync(WorkOrder order, CancellationToken ct = default);

    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
}
