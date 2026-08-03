using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Yedekleme hedefine veri gönderen ve sonucu dönen servis sözleşmesi.
/// </summary>
public interface ISyncTarget
{
    /// <summary>
    /// Bir dizi kaydı yedekleme hedefine gönderir.
    /// </summary>
    /// <param name="records">Gönderilecek kayıtlar.</param>
    /// <param name="cancellationToken">İptal belirteci.</param>
    /// <returns>Gönderimin sonucu.</returns>
    Task<SyncResult> PushAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default);
}
