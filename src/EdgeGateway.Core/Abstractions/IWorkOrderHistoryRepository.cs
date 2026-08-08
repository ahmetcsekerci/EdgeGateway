using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>İş emri zaman çizelgesi (denetim geçmişi) deposu.</summary>
public interface IWorkOrderHistoryRepository
{
    /// <summary>Bir iş emrinin tüm geçmiş girişlerini kronolojik (eskiden yeniye) döner.</summary>
    Task<List<WorkOrderHistory>> GetForWorkOrderAsync(string workOrderId, CancellationToken ct = default);

    Task AddAsync(WorkOrderHistory entry, CancellationToken ct = default);
}
