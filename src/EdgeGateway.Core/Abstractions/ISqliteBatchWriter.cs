using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Toplu (batch) veri yazma işlemleri için sözleşme.
/// </summary>
public interface ISqliteBatchWriter
{
    /// <summary>
    /// Belirtilen kayıtları tek bir transaction içinde topluca yazar.
    /// </summary>
    /// <param name="records">Yazılacak kayıtlar.</param>
    /// <param name="cancellationToken">İptal belirteci.</param>
    Task WriteBatchAsync(IReadOnlyList<SensorRecord> records, CancellationToken cancellationToken = default);
}
