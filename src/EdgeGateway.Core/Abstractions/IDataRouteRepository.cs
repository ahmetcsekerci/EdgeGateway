using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

public interface IDataRouteRepository
{
    Task<IReadOnlyList<DataRoute>> ListAsync(CancellationToken ct = default);
    Task<DataRoute?> GetAsync(string id, CancellationToken ct = default);
    Task UpsertAsync(DataRoute route, CancellationToken ct = default);
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
    Task<DataRouteHealth> GetHealthAsync(string id, CancellationToken ct = default);
    Task RecordSuccessAsync(string id, long acknowledgedId, int delivered, CancellationToken ct = default);
    Task RecordFailureAsync(string id, DeliveryErrorCategory category, string safeError, int rejected, bool deadLetter, CancellationToken ct = default);
}
