using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Scada;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// Adaptörlerden gelen <see cref="TagValue"/> değerlerini tüketen, deadband
/// filtresini uygulayan, alarm motorunu çalıştıran ve belirli bir yığın boyutuna
/// ulaşınca toplu olarak SQLite'a yazan ana işlem hattı arka plan servisi.
/// </summary>
public sealed class IngestionWorker : BackgroundService
{
    /// <summary>
    /// Varsayılan kanal kapasitesi. Yapılandırmada ChannelCapacity değeri 0 veya
    /// negatifse bu kullanılır.
    /// </summary>
    private const int DefaultChannelCapacity = 5000;

    private const int BatchCapacity = 500;

    /// <summary>
    /// Yığın dolmasa bile en geç bu sürede SQLite'a yazılır. Veri kaybı penceresini
    /// sınırlar (çökme durumunda en fazla bu süre kadar veri kaybedilir).
    /// </summary>
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(5);

    private readonly Channel<TagValue> _channel;
    private readonly ITagFilter _tagFilter;
    private readonly ITagRepository _tags;
    private readonly ISqliteBatchWriter _batchWriter;

    // Etiket-başına deadband önbelleği (yalnızca kendi deadband'i > 0 olan etiketler).
    // Diğer etiketler genel (global) deadband filtresine düşer. Yalnızca tek okuyucu
    // (ingestion döngüsü) thread'inde okunur/yazılır → kilit gerekmez; referans atomik
    // olarak değiştirilir. Periyodik olarak tazelenir (etiket düzenlemeleri yansısın).
    private Dictionary<string, double> _tagDeadbands = new(StringComparer.Ordinal);
    private DateTime _lastTagRefresh = DateTime.MinValue;
    private static readonly TimeSpan TagRefreshInterval = TimeSpan.FromSeconds(30);
    private readonly IAlarmEngine _alarmEngine;
    private readonly AlarmEvaluatorService _scadaAlarms;
    private readonly CalculatedTagEvaluator _calculated;
    private readonly TelemetryBroadcaster _broadcaster;
    private readonly IGatewayLeadership _leadership;
    private readonly ILogger<IngestionWorker> _logger;

    // Kanal kapasitesi ve backpressure izleme.
    private readonly int _channelCapacity;
    private long _lastBackpressureLogTicks;
    private static readonly TimeSpan BackpressureLogInterval = TimeSpan.FromSeconds(10);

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

    /// <summary>İzleme için kanal kapasitesi (yapılandırmadan).</summary>
    public int Capacity => _channelCapacity;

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
    /// Kanal kapasitesi <c>ChannelCapacity</c> yapılandırma değerinden okunur;
    /// 0 veya negatifse varsayılan (5 000) kullanılır.
    /// </summary>
    public IngestionWorker(
        ITagFilter tagFilter,
        ITagRepository tags,
        ISqliteBatchWriter batchWriter,
        IAlarmEngine alarmEngine,
        AlarmEvaluatorService scadaAlarms,
        CalculatedTagEvaluator calculated,
        TelemetryBroadcaster broadcaster,
        IGatewayLeadership leadership,
        IConfiguration configuration,
        ILogger<IngestionWorker> logger)
    {
        _tagFilter = tagFilter;
        _tags = tags;
        _batchWriter = batchWriter;
        _alarmEngine = alarmEngine;
        _scadaAlarms = scadaAlarms;
        _calculated = calculated;
        _broadcaster = broadcaster;
        _leadership = leadership;
        _logger = logger;

        var configured = configuration.GetValue<int>("ChannelCapacity");
        _channelCapacity = configured > 0 ? configured : DefaultChannelCapacity;

        _channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(_channelCapacity)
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

        var batch = new List<SensorRecord>(BatchCapacity);
        _logger.LogInformation("IngestionWorker başlatıldı. Kanal kapasitesi: {Capacity}", _channelCapacity);

        var lastFlush = DateTime.UtcNow;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Etiket-başına deadband önbelleğini periyodik tazele (throttle: 30sn).
                await RefreshTagDeadbandsAsync(stoppingToken);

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
                    break;
                }

                while (_channel.Reader.TryRead(out var tagValue))
                {
                    try
                    {
                        var accepted = await HandleValueAsync(tagValue, batch, stoppingToken);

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
    /// Bir <see cref="TagValue"/> değerini alım kanalına yazar.
    /// Kanal doluysa (<see cref="FullMode"/> Wait), bu çağrı senkron/async olarak bekler.
    /// Backpressure durumunda periyodik uyarı loglanır.
    /// </summary>
    public async ValueTask WriteAsync(TagValue value, CancellationToken ct = default)
    {
        var ratio = (double)_channel.Reader.Count / _channelCapacity;
        if (ratio >= 0.80)
        {
            var now = DateTime.UtcNow.Ticks;
            if (now - Interlocked.Read(ref _lastBackpressureLogTicks) > BackpressureLogInterval.Ticks)
            {
                Interlocked.Exchange(ref _lastBackpressureLogTicks, now);
                _logger.LogWarning(
                    "Backpressure: kanal %{FillPercent:F0} dolu ({Current}/{Capacity}). " +
                    "Adaptörler yavaşlatılmalı veya kapasite artırılmalıdır.",
                    ratio * 100, _channel.Reader.Count, _channelCapacity);
            }
        }

        await _channel.Writer.WriteAsync(value, ct);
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
        // Passive instances keep their local database synchronized from the active
        // replica. Values already queued during a role transition must therefore be
        // discarded before they can write telemetry or create duplicate alarms.
        if (!_leadership.IsReady || !_leadership.IsLeader)
        {
            return false;
        }

        if (!ProcessValue(tagValue, _lastKnownValues, batch))
        {
            return false;
        }

        _broadcaster.Enqueue(tagValue);
        await _scadaAlarms.EvaluateAsync(tagValue, ct);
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
        lastKnownValues.TryGetValue(current.TagId, out var previous);

        // Etiketin KENDİ deadband'i tanımlıysa (>0) onu uygula; aksi hâlde genel
        // (global) deadband filtresine düş. Böylece her etiket kendi eşiğiyle süzülür.
        bool pass = _tagDeadbands.TryGetValue(current.TagId, out var perTag) && perTag > 0
            ? DeadbandFilter.Passes(current, previous, perTag)
            : _tagFilter.ShouldProcess(current, previous);

        if (!pass)
        {
            return false;
        }

        lock (_lastKnownLock)
        {
            _lastKnownValues[current.TagId] = current;
        }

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
    /// Etiket-başına deadband önbelleğini yeniler (throttle: <see cref="TagRefreshInterval"/>).
    /// Yalnızca kendi <c>Deadband &gt; 0</c> olan etiketler eklenir; diğerleri genel filtreye
    /// düşer. Etiket deposu okunamazsa mevcut önbellek korunur (alım hattı bozulmaz).
    /// </summary>
    private async Task RefreshTagDeadbandsAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow - _lastTagRefresh < TagRefreshInterval)
        {
            return;
        }
        _lastTagRefresh = DateTime.UtcNow;

        try
        {
            var all = await _tags.GetAllAsync(ct);
            var map = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var t in all)
            {
                if (t.Deadband > 0 && !string.IsNullOrEmpty(t.TagId))
                {
                    map[t.TagId] = t.Deadband;
                }
            }
            // Referans atomik olarak değiştirilir (tek okuyucu thread).
            _tagDeadbands = map;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Etiket-başına deadband önbelleği yenilenemedi; mevcut önbellek korunuyor.");
        }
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

        if (!_leadership.IsReady || !_leadership.IsLeader)
        {
            _logger.LogDebug(
                "HA rolü pasife geçti; sırada kalan {Count} telemetri kaydı yazılmadan bırakıldı.",
                batch.Count);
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
