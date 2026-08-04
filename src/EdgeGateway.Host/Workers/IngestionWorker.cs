using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Scada;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// Adaptörlerden gelen <see cref="TagValue"/> değerlerini tüketen, deadband
/// filtresini uygulayan, alarm motorunu çalıştıran ve belirli bir yığın boyutuna
/// ulaşınca toplu olarak SQLite'a yazan ana işlem hattı arka plan servisi.
/// </summary>
public sealed class IngestionWorker : BackgroundService
{
    private const int ChannelCapacity = 5000;
    private const int BatchCapacity = 500;

    /// <summary>
    /// Yığın dolmasa bile en geç bu sürede SQLite'a yazılır. Veri kaybı penceresini
    /// sınırlar (çökme durumunda en fazla bu süre kadar veri kaybedilir).
    /// </summary>
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);

    private readonly Channel<TagValue> _channel;
    private readonly ITagFilter _tagFilter;
    private readonly ISqliteBatchWriter _batchWriter;
    private readonly IAlarmEngine _alarmEngine;
    private readonly AlarmEvaluatorService _scadaAlarms;
    private readonly CalculatedTagEvaluator _calculated;
    private readonly TelemetryBroadcaster _broadcaster;
    private readonly ILogger<IngestionWorker> _logger;

    // İzleme ve canlı görünüm için her etiketin son bilinen değeri.
    private readonly Dictionary<string, TagValue> _lastKnownValues = new();
    private readonly object _lastKnownLock = new();

    // Alım hızı (ingest rate) ölçümü — kayan pencere.
    private const double RateWindowSeconds = 5.0;
    private readonly object _rateLock = new();
    private long _totalProcessed;
    private long _rateWindowCount;
    private DateTime _rateWindowStart = DateTime.UtcNow;
    private double _lastRate;

    /// <summary>Adaptörlerin veri yazabilmesi için dışarıya açık kanal yazıcısı.</summary>
    public ChannelWriter<TagValue> Writer => _channel.Writer;

    /// <summary>İzleme için kanalda bekleyen (tamponlanan) öğe sayısı.</summary>
    public long PendingCount => _channel.Reader.Count;

    /// <summary>İzleme için kanal kapasitesi.</summary>
    public int Capacity => ChannelCapacity;

    /// <summary>Ağ geçidi açıldığından bu yana işlenen toplam değer sayısı.</summary>
    public long TotalProcessed => Interlocked.Read(ref _totalProcessed);

    /// <summary>
    /// Saniyede işlenen değer sayısı. Kayan pencere (varsayılan 5sn) üzerinden
    /// hesaplanır; pencere dolmadan sorgulanırsa son hesaplanan değer döner.
    /// </summary>
    public double IngestRatePerSecond
    {
        get
        {
            lock (_rateLock)
            {
                var elapsed = (DateTime.UtcNow - _rateWindowStart).TotalSeconds;
                if (elapsed >= RateWindowSeconds)
                {
                    _lastRate = _rateWindowCount / elapsed;
                    _rateWindowCount = 0;
                    _rateWindowStart = DateTime.UtcNow;
                }

                return Math.Round(_lastRate, 2);
            }
        }
    }

    /// <summary>İzleme için her etiketin son bilinen değerlerinin anlık kopyası.</summary>
    public IReadOnlyList<TagValue> GetLastKnownValues()
    {
        lock (_lastKnownLock)
        {
            return _lastKnownValues.Values.ToList();
        }
    }

    /// <summary>
    /// Yapıcı: kanalı kurar ve bağımlılıkları enjekte eder.
    /// </summary>
    /// <param name="tagFilter">Deadband vb. filtreleme sözleşmesi.</param>
    /// <param name="batchWriter">Toplu SQLite yazıcısı.</param>
    /// <param name="alarmEngine">Alarm kural değerlendirme motoru (eski).</param>
    /// <param name="scadaAlarms">SCADA alarm değerlendirme motoru.</param>
    /// <param name="calculated">Hesaplanan (türetilmiş) etiket motoru.</param>
    /// <param name="broadcaster">Canlı değerleri SignalR'a yayınlayan servis.</param>
    /// <param name="logger">Günlükçü.</param>
    public IngestionWorker(
        ITagFilter tagFilter,
        ISqliteBatchWriter batchWriter,
        IAlarmEngine alarmEngine,
        AlarmEvaluatorService scadaAlarms,
        CalculatedTagEvaluator calculated,
        TelemetryBroadcaster broadcaster,
        ILogger<IngestionWorker> logger)
    {
        _tagFilter = tagFilter;
        _batchWriter = batchWriter;
        _alarmEngine = alarmEngine;
        _scadaAlarms = scadaAlarms;
        _calculated = calculated;
        _broadcaster = broadcaster;
        _logger = logger;

        _channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(ChannelCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Son bilinen değerler alan sözlüğünde tutulur; döngü başında temizlenir.
        lock (_lastKnownLock)
        {
            _lastKnownValues.Clear();
        }

        // Yığın listesi: kapasite 500 olarak başlatılır, yazma sonrası yeni liste oluşturulur.
        var batch = new List<SensorRecord>(BatchCapacity);

        _logger.LogInformation("IngestionWorker başlatıldı. Kanal kapasitesi: {Capacity}", ChannelCapacity);

        // Yığın; ya BatchCapacity dolunca ya da FlushInterval geçince yazılır.
        // ZAMAN TABANLI FLUSH KRİTİKTİR: yalnızca boyut tetikleyicisi varken az
        // sayıda etiketli kurulumlarda (örn. 9 etiket @ 500ms) 500 kayda ulaşmak
        // dakikalar sürüyor ve o süre boyunca veri yalnızca bellekte kalıyordu —
        // çökme/yeniden başlatma durumunda tamamen kayboluyordu.
        var lastFlush = DateTime.UtcNow;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Veri bekle; ancak flush zamanı geldiğinde uyanmak için zaman aşımı koy.
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                waitCts.CancelAfter(FlushInterval);

                bool channelOpen = true;
                try
                {
                    channelOpen = await _channel.Reader.WaitToReadAsync(waitCts.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // Flush zaman aşımı — veri yok, aşağıda süre kontrolü yapılır.
                }

                if (!channelOpen)
                {
                    break; // Kanal tamamlandı.
                }

                // Kuyruktaki tüm hazır değerleri işle (senkron drenaj).
                while (_channel.Reader.TryRead(out var tagValue))
                {
                    try
                    {
                        // Fiziksel değeri işle.
                        var accepted = await HandleValueAsync(tagValue, batch, stoppingToken);

                        // Bu değere bağımlı hesaplanan etiketleri üret ve
                        // ONLARI DA aynı hattan geçir: geçmiş + alarm + SignalR.
                        // (Hesaplanan etiket, fiziksel etiketle birebir aynı muameleyi görür.)
                        foreach (var derived in _calculated.OnTagValue(tagValue))
                        {
                            await HandleValueAsync(derived, batch, stoppingToken);
                        }

                        if (accepted && batch.Count >= BatchCapacity)
                        {
                            await FlushBatchAsync(batch, stoppingToken);
                            batch = new List<SensorRecord>(BatchCapacity);
                            lastFlush = DateTime.UtcNow;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex,
                            "IngestionWorker değer işlerken beklenmeyen hata oluştu. TagId: {TagId}", tagValue.TagId);
                    }
                }

                // Zaman tabanlı flush.
                if (batch.Count > 0 && DateTime.UtcNow - lastFlush >= FlushInterval)
                {
                    try
                    {
                        await FlushBatchAsync(batch, stoppingToken);
                        batch = new List<SensorRecord>(BatchCapacity);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Zamanlı toplu yazma başarısız; kayıtlar bir sonraki denemede yazılacak.");
                    }
                    finally
                    {
                        lastFlush = DateTime.UtcNow;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("IngestionWorker durduruluyor; kalan {Count} kayıt yazılıyor.", batch.Count);
        }

        // Kalan kayıtları yaz (kanal kapandığında veya durdurma isteğinde).
        if (batch.Count > 0)
        {
            try
            {
                await FlushBatchAsync(batch, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Kapanışta kalan kayıtlar yazılırken hata oluştu.");
            }
        }

        _logger.LogInformation("IngestionWorker durduruldu.");
    }

    /// <summary>
    /// Tek bir değeri hattın tamamından geçirir: deadband filtresi → canlı yayın
    /// → alarm değerlendirmesi → yığına ekleme. Fiziksel ve hesaplanan etiketler
    /// için ortaktır.
    /// </summary>
    /// <returns>Değer filtreden geçip yığına eklendiyse true.</returns>
    private async Task<bool> HandleValueAsync(
        TagValue tagValue,
        List<SensorRecord> batch,
        CancellationToken ct)
    {
        if (!ProcessValue(tagValue, _lastKnownValues, batch))
        {
            return false;
        }

        // Canlı görünüm için SignalR yayın kuyruğuna ekle (non-blocking).
        _broadcaster.Enqueue(tagValue);

        // SCADA alarm kuralları (HighHigh/High/Low/LowLow/DigitalMatch).
        await _scadaAlarms.EvaluateAsync(tagValue, ct);

        // Eski alarm motoru (geriye dönük uyumluluk).
        await _alarmEngine.EvaluateAsync(tagValue, ct);

        return true;
    }

    /// <summary>
    /// Deadband filtresini uygular, geçen değerler için son bilinen değeri günceller
    /// ve yığına bir kayıt ekler. Filtreden geçtiyse <c>true</c> döner.
    /// </summary>
    private bool ProcessValue(
        TagValue current,
        IDictionary<string, TagValue> lastKnownValues,
        ICollection<SensorRecord> batch)
    {
        // Önceki değer varsa filtreye ilet, yoksa null ile ilet (filtre ilk değeri işler).
        lastKnownValues.TryGetValue(current.TagId, out var previous);

        if (!_tagFilter.ShouldProcess(current, previous))
        {
            return false;
        }

        // Son bilinen değeri güncelle (izleme görünümü için kilitle korunur).
        lock (_lastKnownLock)
        {
            _lastKnownValues[current.TagId] = current;
        }

        // Alım hızı sayaçları.
        Interlocked.Increment(ref _totalProcessed);
        lock (_rateLock)
        {
            _rateWindowCount++;
        }

        batch.Add(new SensorRecord
        {
            TagId = current.TagId,
            Timestamp = current.Timestamp,
            Value = current.Value,
            Quality = current.Quality,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        return true;
    }

    /// <summary>
    /// Yığındaki kayıtları toplu olarak yazar ve loglar.
    /// </summary>
    private async Task FlushBatchAsync(List<SensorRecord> batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            await _batchWriter.WriteBatchAsync(batch, cancellationToken);
            _logger.LogDebug("Toplu yazma tamamlandı: {Count} kayıt.", batch.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toplu yazma sırasında hata oluştu: {Count} kayıt yazılamadı.", batch.Count);
            throw;
        }
    }
}