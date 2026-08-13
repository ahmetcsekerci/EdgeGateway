using System.Collections.Concurrent;
using EdgeGateway.Core.Models;
using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Api;

/// <summary>
/// SignalR üzerinden React ön yüzüne gönderilen canlı etiket değeri.
/// Kablo formatı ön yüzdeki <c>TagValue</c> arayüzüyle birebir eşleşir.
/// </summary>
public sealed class TagValueDto
{
    public string TagId { get; set; } = string.Empty;
    public double Value { get; set; }

    /// <summary>0=Good, 1=Uncertain, 2=Bad (<see cref="Quality"/> ile aynı).</summary>
    public int Quality { get; set; }

    /// <summary>Ağ geçidinin değeri işlediği an (ISO-8601, UTC).</summary>
    public string Timestamp { get; set; } = string.Empty;

    /// <summary>Kaynak cihazın (PLC/OPC UA sunucusu) bildirdiği zaman damgası.</summary>
    public string SourceTimestamp { get; set; } = string.Empty;

    public static TagValueDto From(in TagValue value) => new()
    {
        TagId = value.TagId,
        Value = value.Value,
        Quality = (int)value.Quality,
        Timestamp = DateTimeOffset.UtcNow.ToString("O"),
        SourceTimestamp = value.Timestamp.ToString("O")
    };
}

/// <summary>Alarm temizlenme olayının kablo formatı (AOT-güvenli, anonim tip değil).</summary>
public sealed class AlarmClearedDto
{
    public long RuleId { get; set; }
    public string TagId { get; set; } = string.Empty;
    public DateTimeOffset ClearedAt { get; set; }
}

/// <summary>
/// Canlı telemetriyi SignalR'a yayınlayan servis.
///
/// Her değeri tek tek göndermek yerine değerler etiket bazında birleştirilir
/// (coalescing) ve sabit aralıklarla tek bir toplu mesaj olarak iletilir.
/// Böylece yüksek frekanslı OPC UA abonelikleri WebSocket bağlantısını boğmaz:
/// N etiket için saniyede en fazla (1000/FlushIntervalMs) mesaj gönderilir.
/// </summary>
public sealed class TelemetryBroadcaster : BackgroundService
{
    private const int FlushIntervalMs = 250;

    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<TelemetryBroadcaster> _logger;

    // TagId → en son değer. Aynı etiket için gelen yeni değer eskisini ezer.
    private readonly ConcurrentDictionary<string, TagValueDto> _pending = new();

    public TelemetryBroadcaster(IHubContext<EdgeHub> hub, ILogger<TelemetryBroadcaster> logger)
    {
        _hub = hub;
        _logger = logger;
    }

    /// <summary>
    /// Bir değeri yayın kuyruğuna ekler. Kilitsiz ve non-blocking'dir;
    /// veri hattı iş parçacığından güvenle çağrılabilir.
    /// </summary>
    public void Enqueue(in TagValue value)
    {
        _pending[value.TagId] = TagValueDto.From(value);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        _logger.LogInformation(
            "TelemetryBroadcaster başlatıldı (yayın aralığı {Interval}ms).", FlushIntervalMs);

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(FlushIntervalMs));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (_pending.IsEmpty) continue;

                // Anlık görüntüyü al ve kuyruğu boşalt.
                var batch = new List<TagValueDto>(_pending.Count);
                foreach (var tagId in _pending.Keys)
                {
                    if (_pending.TryRemove(tagId, out var dto))
                    {
                        batch.Add(dto);
                    }
                }

                if (batch.Count == 0) continue;

                try
                {
                    await _hub.Clients.All.SendAsync("TagValueBatch", batch, stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Telemetri yayını başarısız ({Count} değer düştü).", batch.Count);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Beklenen kapanış akışı.
        }

        _logger.LogInformation("TelemetryBroadcaster durduruldu.");
    }
}
