using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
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

    private readonly Channel<TagValue> _channel;
    private readonly ITagFilter _tagFilter;
    private readonly ISqliteBatchWriter _batchWriter;
    private readonly IAlarmEngine _alarmEngine;
    private readonly ILogger<IngestionWorker> _logger;

    // İzleme ve canlı görünüm için her etiketin son bilinen değeri.
    private readonly Dictionary<string, TagValue> _lastKnownValues = new();
    private readonly object _lastKnownLock = new();

    /// <summary>Adaptörlerin veri yazabilmesi için dışarıya açık kanal yazıcısı.</summary>
    public ChannelWriter<TagValue> Writer => _channel.Writer;

    /// <summary>İzleme için kanalda bekleyen (tamponlanan) öğe sayısı.</summary>
    public long PendingCount => _channel.Reader.Count;

    /// <summary>İzleme için kanal kapasitesi.</summary>
    public int Capacity => ChannelCapacity;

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
    /// <param name="alarmEngine">Alarm kural değerlendirme motoru.</param>
    /// <param name="logger">Günlükçü.</param>
    public IngestionWorker(
        ITagFilter tagFilter,
        ISqliteBatchWriter batchWriter,
        IAlarmEngine alarmEngine,
        ILogger<IngestionWorker> logger)
    {
        _tagFilter = tagFilter;
        _batchWriter = batchWriter;
        _alarmEngine = alarmEngine;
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

        try
        {
            await foreach (var tagValue in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    var processed = ProcessValue(tagValue, _lastKnownValues, batch);
                    if (processed)
                    {
                        // Alarm kurallarını değerlendir (fire-and-forget değil, await ediyoruz).
                        await _alarmEngine.EvaluateAsync(tagValue, stoppingToken);

                        if (batch.Count >= BatchCapacity)
                        {
                            await FlushBatchAsync(batch, stoppingToken);
                            // Yazma sonrası yeni liste oluştur (dolu olan artık kullanılmıyor).
                            batch = new List<SensorRecord>(BatchCapacity);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "IngestionWorker değer işlerken beklenmeyen hata oluştu. TagId: {TagId}", tagValue.TagId);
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