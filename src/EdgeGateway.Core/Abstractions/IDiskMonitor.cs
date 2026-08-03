namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Belirtilen disk yolunun doluluk yüzdesini döndüren servis sözleşmesi.
/// </summary>
public interface IDiskMonitor
{
    /// <summary>
    /// <paramref name="path"/> üzerinde bulunan dosya sisteminin doluluk yüzdesini
    /// (0–100 arası) döndürür. Sorgulanamıyorsa 0 döner.
    /// </summary>
    /// <param name="path">Dolum oranı kontrol edilecek disk yolu.</param>
    Task<double> GetUsagePercentageAsync(string path, CancellationToken cancellationToken = default);
}
