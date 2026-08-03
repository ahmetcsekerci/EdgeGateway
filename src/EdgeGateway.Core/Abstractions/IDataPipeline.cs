namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Adaptörleri kaydedip birleştiren ve çalıştıran ana veri hattı sözleşmesi.
/// </summary>
public interface IDataPipeline
{
    /// <summary>Hatta bir protokol adaptörü kaydeder.</summary>
    void Register(IProtocolAdapter adapter);

    /// <summary>Kayıtlı tüm adaptörleri başlatır.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Kayıtlı tüm adaptörleri durdurur.</summary>
    Task StopAsync();
}
