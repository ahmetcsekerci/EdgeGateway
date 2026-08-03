using System.Text.Json.Serialization;
using System.Threading.Channels;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>
/// Bağımsız bir protokol adaptörünün çalışma zamanı sağlık durumu.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AdapterHealth
{
    /// <summary>Adaptör henüz başlatılmadı.</summary>
    Stopped,

    /// <summary>Adaptör sağlıklı çalışıyor, veri akışı aktif.</summary>
    Healthy,

    /// <summary>Bağlantı kopuk; adaptör yeniden bağlanmaya çalışıyor.</summary>
    Degraded,

    /// <summary>Kritik hata nedeniyle adaptör çalışamaz durumda.</summary>
    Faulted
}

/// <summary>
/// Protokol adaptörü yapılandırma bilgisi — REST API üzerinden gönderilir / alınır.
/// <c>AdapterType</c> değeri DI konteynerinde hangi <see cref="IProtocolAdapterFactory"/>
/// uygulamasının kullanılacağını belirler (örn. "ModbusTcp", "OpcUa").
/// </summary>
public sealed class AdapterConfiguration
{
    /// <summary>Bu adaptöre verilen benzersiz örnek adı (örn. "PLC-Line-1").</summary>
    public string InstanceName { get; set; } = string.Empty;

    /// <summary>Adaptör tipi anahtarı (örn. "ModbusTcp"). Fabrika seçiminde kullanılır.</summary>
    public string AdapterType { get; set; } = string.Empty;

    /// <summary>Adaptöre özgü bağlantı parametreleri (JSON blob). ModbusTcp için: Host, Port, SlaveId, PollIntervalMs, TimeoutMs, RetryCount, ScanRate.</summary>
    public System.Text.Json.Nodes.JsonObject? Parameters { get; set; }

    /// <summary>Bu adaptöre atanmış etiket eşlemeleri (isteğe bağlı, yoksa keşif yapılır).</summary>
    public List<TagDefinition>? Tags { get; set; }

    /// <summary>Otomatik başlat (<c>true</c>) veya manuel başlat (<c>false</c>).</summary>
    public bool AutoStart { get; set; } = true;
}

/// <summary>
/// Sektöre özel protokol adaptörlerinin uygulayacağı asenkron sözleşme.
/// Adaptörler, <see cref="StartAsync"/> çağrıldığında
/// <see cref="ChannelWriter{TagValue}"/> üzerinden veri hattına değer yazar.
/// </summary>
public interface IProtocolAdapter : IAsyncDisposable
{
    /// <summary>Adaptörün benzersiz, okunabilir örnek adı (loglama ve izleme için).</summary>
    string InstanceName { get; }

    /// <summary>Adaptör tipi (örn. "ModbusTcp", "OpcUa").</summary>
    string AdapterType { get; }

    /// <summary>Adaptörün güncel sağlık durumu.</summary>
    AdapterHealth Health { get; }

    /// <summary>Son başarılı okuma zaman damgası (UTC).</summary>
    DateTime? LastSuccessfulRead { get; }

    /// <summary>Toplam başarılı okuma sayısı.</summary>
    long SuccessfulReadCount { get; }

    /// <summary>Toplam başarısız okuma sayısı.</summary>
    long FailedReadCount { get; }

    /// <summary>Adaptör konfigürasyonunu getirir.</summary>
    AdapterConfiguration Configuration { get; }

    /// <summary>
    /// Adaptörü başlatır. <paramref name="output"/> üzerinden ana işlem hattına
    /// <see cref="TagValue"/> örnekleri yazılır.
    /// </summary>
    /// <param name="output">Veri hattının açıkta bıraktığı yazıcı kanal.</param>
    /// <param name="cancellationToken">İptal belirteci.</param>
    Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default);

    /// <summary>Adaptörü durdurur ve bağlı kaynakları serbest bırakır.</summary>
    Task StopAsync();

    /// <summary>Bağlantı koptuğunda veya manuel tetiklemeyle yeniden bağlanmayı dener.</summary>
    Task ReconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Etiket eşleme listesini çalışma zamanında günceller ve aktif tarama setini yeniler.</summary>
    Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IProtocolAdapter"/> örneklerini oluşturan fabrika sözleşmesi.
/// Her protokol tipi için bir fabrika uygulaması DI konteynerine kaydedilir.
/// </summary>
public interface IProtocolAdapterFactory
{
    /// <summary>Bu fabrikanın üretebileceği adaptör tipi anahtarı (örn. "ModbusTcp").</summary>
    string AdapterType { get; }

    /// <summary>Verilen konfigürasyon ile yeni bir adaptör örneği oluşturur.</summary>
    IProtocolAdapter Create(AdapterConfiguration configuration);
}