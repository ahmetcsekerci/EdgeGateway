using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Enerji tüketimi hesaplama motoru.
/// Elektrik sayacı etiketlerinden kWh, tepe güç ve maliyet tahmini üretir.
/// </summary>
public interface IEnergyEngine
{
    /// <summary>
    /// Belirtilen zaman penceresi için enerji anlık görüntüsünü hesaplar.
    /// </summary>
    /// <param name="windowHours">Geriye dönük hesaplanacak saat aralığı (varsayılan: son 24 saat)</param>
    Task<EnergySnapshot> CalculateAsync(double windowHours = 24, CancellationToken ct = default);

    /// <summary>
    /// Son hesaplanan enerji değerini döndürür (önbellekten).
    /// </summary>
    EnergySnapshot? LastSnapshot { get; }
}