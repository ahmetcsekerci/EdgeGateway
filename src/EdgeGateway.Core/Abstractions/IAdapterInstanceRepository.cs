using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Kalıcı adaptör örneği (cihaz) tanımlarının deposu (adapter_instances tablosu).
/// </summary>
public interface IAdapterInstanceRepository
{
    Task<List<AdapterInstanceRecord>> GetAllAsync(CancellationToken ct = default);

    Task<AdapterInstanceRecord?> GetByIdAsync(string id, CancellationToken ct = default);

    /// <summary>Kaydı ekler veya (aynı Id varsa) günceller.</summary>
    Task UpsertAsync(AdapterInstanceRecord record, CancellationToken ct = default);

    Task<bool> DeleteAsync(string id, CancellationToken ct = default);

    Task<int> CountAsync(CancellationToken ct = default);
}
