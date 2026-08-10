using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// OEE (Overall Equipment Effectiveness) hesaplama motoru.
/// Gerçek zamanlı etiket verilerinden Availability, Performance, Quality hesaplar.
/// </summary>
public interface IOeeEngine
{
    /// <summary>
    /// Belirtilen zaman penceresi için OEE anlık görüntüsünü hesaplar.
    /// </summary>
    /// <param name="windowHours">Geriye dönük hesaplanacak saat aralığı (varsayılan: son 8 saat / vardiya)</param>
    Task<OeeSnapshot> CalculateAsync(double windowHours = 8, CancellationToken ct = default);

    /// <summary>Kesin bir UTC zaman aralığı için OEE hesaplar.</summary>
    Task<OeeSnapshot> CalculateRangeAsync(
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Duruş kırılımını (neden → dakika) döndürür.
    /// </summary>
    Task<Dictionary<string, double>> GetDowntimeBreakdownAsync(double windowHours = 24, CancellationToken ct = default);

    /// <summary>
    /// Gerçek zamanlı metrikleri, duruş Pareto'sunu ve vardiya karşılaştırmasını
    /// tek tutarlı zaman penceresi için üretir.
    /// </summary>
    Task<OeeDashboardSnapshot> GetDashboardAsync(
        double windowHours = 24,
        double shiftHours = 8,
        CancellationToken ct = default);

    /// <summary>
    /// Son hesaplanan OEE değerini döndürür (önbellekten, yeniden hesaplama yapmaz).
    /// </summary>
    OeeSnapshot? LastSnapshot { get; }
}
