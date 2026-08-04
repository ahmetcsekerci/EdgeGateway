using System.Globalization;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// Trend grafikleri için zaman aralığına göre geçmiş telemetri sorgusu.
/// Ham seriyi çeker, LTTB ile altörnekler ve sabit sayıda noktaya indirir.
/// </summary>
public sealed class HistoryQueryService
{
    /// <summary>Tek sorguda okunacak azami ham satır (bellek koruması).</summary>
    private const int MaxRawRows = 200_000;

    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger<HistoryQueryService> _logger;

    public HistoryQueryService(ISqliteConnectionFactory db, ILogger<HistoryQueryService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Belirtilen etiket ve zaman aralığı için altörneklenmiş seriyi döndürür.
    /// </summary>
    public async Task<TrendSeries> GetTrendAsync(
        string tagId,
        DateTimeOffset from,
        DateTimeOffset to,
        int maxPoints,
        CancellationToken ct = default)
    {
        maxPoints = Math.Clamp(maxPoints, 10, 5000);

        var raw = new List<DataPoint>();

        using (var conn = _db.CreateConnection())
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT Timestamp, Value
                FROM SensorData
                WHERE TagId = @TagId AND Timestamp >= @From AND Timestamp <= @To
                ORDER BY Timestamp ASC
                LIMIT {MaxRawRows}
                """;
            cmd.Parameters.AddWithValue("@TagId", tagId);
            cmd.Parameters.AddWithValue("@From", from.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@To", to.ToString("O", CultureInfo.InvariantCulture));

            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                raw.Add(new DataPoint
                {
                    Timestamp = DateTimeOffset.Parse(
                        reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    Value = reader.GetDouble(1),
                });
            }
        }

        var sampled = Lttb.Downsample(raw, maxPoints);

        _logger.LogDebug(
            "Trend {TagId}: {Raw} ham nokta → {Sampled} nokta ({From:o}..{To:o})",
            tagId, raw.Count, sampled.Count, from, to);

        var series = new TrendSeries
        {
            TagId = tagId,
            RawCount = raw.Count,
            Points = sampled,
        };

        if (raw.Count > 0)
        {
            series.Min = raw.Min(p => p.Value);
            series.Max = raw.Max(p => p.Value);
            series.Avg = raw.Average(p => p.Value);
            series.Last = raw[^1].Value;
        }

        return series;
    }
}

/// <summary>Tek bir etiketin trend serisi ve özet istatistikleri.</summary>
public sealed class TrendSeries
{
    public string TagId { get; set; } = string.Empty;

    /// <summary>Altörnekleme öncesi ham nokta sayısı.</summary>
    public int RawCount { get; set; }

    public double Min { get; set; }
    public double Max { get; set; }
    public double Avg { get; set; }
    public double Last { get; set; }

    public List<DataPoint> Points { get; set; } = new();
}

/// <summary>Çok etiketli trend yanıtı.</summary>
public sealed class TrendResponse
{
    public DateTimeOffset From { get; set; }
    public DateTimeOffset To { get; set; }
    public int MaxPoints { get; set; }
    public List<TrendSeries> Series { get; set; } = new();
}
