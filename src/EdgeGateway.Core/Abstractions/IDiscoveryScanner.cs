using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Ağ/PLC üzerindeki etiketleri otomatik tarayıp keşfeden tarayıcı.
/// Modbus register'larını veya OPC UA node'larını tarar.
/// </summary>
public interface IDiscoveryScanner
{
    /// <summary>
    /// Belirtilen adaptör protokolü üzerinden etiket keşfi yapar.
    /// </summary>
    /// <param name="adapterType">Protokol türü (modbus, opcua, mqtt)</param>
    /// <param name="connectionString">Bağlantı parametreleri (host:port, register aralıkları vs.)</param>
    /// <param name="ct">İptal tokeni</param>
    /// <returns>Keşfedilen etiket tanımları listesi</returns>
    Task<IReadOnlyList<TagDefinition>> DiscoverAsync(
        string adapterType,
        string connectionString,
        CancellationToken ct = default);

    /// <summary>
    /// Keşif taramasının canlı durumunu döndürür.
    /// </summary>
    DiscoveryProgress CurrentProgress { get; }

    /// <summary>
    /// Keşfedilen etiketleri toplu olarak veritabanına yazar.
    /// </summary>
    /// <param name="tags">İçe aktarılacak etiket listesi</param>
    /// <param name="repository">Etiket deposu</param>
    /// <param name="ct">İptal tokeni</param>
    /// <returns>Başarıyla içe aktarılan etiket sayısı</returns>
    Task<int> ImportDiscoveredAsync(
        IEnumerable<TagDefinition> tags,
        ITagRepository repository,
        CancellationToken ct = default);
}

/// <summary>
/// Keşif taraması ilerleme durumu.
/// </summary>
public sealed class DiscoveryProgress
{
    public bool IsScanning { get; set; }
    public int TagsDiscovered { get; set; }
    public int TotalScanned { get; set; }
    public int Errors { get; set; }
    public string? CurrentAddress { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ErrorMessage { get; set; }
}