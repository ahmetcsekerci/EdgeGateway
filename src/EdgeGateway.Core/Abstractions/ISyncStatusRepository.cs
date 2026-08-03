using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Senkronizasyon durum bilgilerini okuyup yazan depo sözleşmesi.
/// </summary>
public interface ISyncStatusRepository
{
    /// <summary>
    /// Belirtilen tablo için son kayıtlı senkronizasyon durumunu getirir (yoksa null).
    /// </summary>
    Task<SyncStatusRecord?> GetAsync(string tableName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Belirtilen tablo için senkronizasyon durumunu kaydeder veya günceller.
    /// </summary>
    Task UpsertAsync(SyncStatusRecord record, CancellationToken cancellationToken = default);
}
