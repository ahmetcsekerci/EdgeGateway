namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Veri saklama ve acil temizleme işlemini başlatan tekil sözleşme.
/// </summary>
public interface IRetentionEngine
{
    /// <summary>
    /// Disk basıncına göre veri temizleme/purge işlemini senkron olarak çalıştırır.
    /// </summary>
    /// <param name="cancellationToken">İptal belirteci.</param>
    Task RunAsync(CancellationToken cancellationToken = default);
}
