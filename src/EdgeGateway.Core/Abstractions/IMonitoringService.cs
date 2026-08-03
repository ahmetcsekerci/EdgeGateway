using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// İzleme ekranlarını besleyen okuma-yönlü servis sözleşmesi.
/// Son değerler, zaman serileri ve genel durum özeti bu servis üzerinden döner.
/// </summary>
public interface IMonitoringService
{
    /// <summary>
    /// Her etiket için en son bilinen değeri içeren anlık görüntüleri getirir.
    /// </summary>
    Task<IReadOnlyList<TagSnapshot>> GetLatestSnapshotsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Belirtilen etiket için son <paramref name="limit"/> veri noktasını zaman sırasıyla getirir.
    /// </summary>
    Task<IReadOnlyList<DataPoint>> GetSeriesAsync(string tagId, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ağ geçidinin genel durum özetini getirir.
    /// </summary>
    Task<GatewayStatus> GetGatewayStatusAsync(CancellationToken cancellationToken = default);
}
