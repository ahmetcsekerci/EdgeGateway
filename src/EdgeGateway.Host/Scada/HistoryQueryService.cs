using System.Globalization;
using System.Text;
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

    /// <summary>
    /// Exports raw telemetry data for the requested tags and time range as a CSV byte array.
    /// No LTTB downsampling — returns all raw rows up to MaxRawRows per tag.
    /// Columns: TagId, Timestamp (ISO 8601), Value, Quality
    /// </summary>
    public async Task<byte[]> ExportRawHistoryCsvAsync(
        string[] tagIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF'); // BOM
        sb.AppendLine("TagId,Timestamp,Value,Quality");

        foreach (var tagId in tagIds)
        {
            using var conn = _db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                SELECT Timestamp, Value, Quality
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
                var timestamp = DateTimeOffset.Parse(
                    reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                var value = reader.GetDouble(1);
                var quality = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);

                // Escape CSV fields properly
                sb.Append(EscapeCsvField(tagId)).Append(',');
                sb.Append(EscapeCsvField(timestamp.ToString("O"))).Append(',');
                sb.Append(value.ToString("G", CultureInfo.InvariantCulture)).Append(',');
                sb.AppendLine(EscapeCsvField(quality));
            }
        }

        _logger.LogInformation(
            "Raw history CSV exported: {TagCount} tags, {From}..{To}",
            tagIds.Length, from, to);

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static string EscapeCsvField(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var needsQuoting = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        if (needsQuoting) return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }

    /// <summary>
    /// Zaman-kovalı (time-bucket) toplama: verilen aralığı <paramref name="bucketSeconds"/>
    /// saniyelik kovalara böler ve her kova için sayım/min/max/ortalama döndürür. Uzun
    /// aralıkların (gün/hafta) ham noktaya boğulmadan özetlenmesini sağlar.
    ///
    /// Zaman damgası ISO-8601 metin olarak saklanır ("O"); SQLite <c>strftime</c> ile
    /// güvenilir ayrıştırma için ilk 19 karakter (saniye çözünürlüğü, UTC) kullanılır.
    /// </summary>
    public async Task<AggregateResponse> AggregateAsync(
        IReadOnlyList<string> tagIds,
        DateTimeOffset from,
        DateTimeOffset to,
        int bucketSeconds,
        CancellationToken ct = default)
    {
        var bucket = Math.Max(1, bucketSeconds);
        var response = new AggregateResponse { From = from, To = to, BucketSeconds = bucket };

        using var conn = _db.CreateConnection();
        conn.Open();

        foreach (var tagId in tagIds.Distinct(StringComparer.Ordinal))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT (CAST(strftime('%s', substr(Timestamp, 1, 19)) AS INTEGER) / @Bucket) * @Bucket AS bkt,
                       COUNT(*) AS cnt, MIN(Value) AS mn, MAX(Value) AS mx, AVG(Value) AS av
                FROM SensorData
                WHERE TagId = @TagId AND Timestamp >= @From AND Timestamp <= @To
                GROUP BY bkt
                ORDER BY bkt ASC
                """;
            cmd.Parameters.AddWithValue("@Bucket", bucket);
            cmd.Parameters.AddWithValue("@TagId", tagId);
            cmd.Parameters.AddWithValue("@From", from.ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@To", to.ToString("O", CultureInfo.InvariantCulture));

            var series = new AggregateSeries { TagId = tagId };
            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(0)) continue;
                series.Buckets.Add(new AggregateBucket
                {
                    BucketStart = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(0)),
                    Count = reader.GetInt64(1),
                    Min = reader.GetDouble(2),
                    Max = reader.GetDouble(3),
                    Avg = reader.GetDouble(4),
                });
            }
            response.Series.Add(series);
        }

        _logger.LogInformation(
            "Aggregate: {Tags} etiket, kova={Bucket}sn, {From}..{To}", tagIds.Count, bucket, from, to);
        return response;
    }
}

/// <summary>Bir zaman kovasının özeti.</summary>
public sealed class AggregateBucket
{
    public DateTimeOffset BucketStart { get; set; }
    public long Count { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
    public double Avg { get; set; }
}

/// <summary>Tek etiketin kovalanmış (aggregated) serisi.</summary>
public sealed class AggregateSeries
{
    public string TagId { get; set; } = string.Empty;
    public List<AggregateBucket> Buckets { get; set; } = new();
}

/// <summary>Çok etiketli zaman-kovalı toplama yanıtı.</summary>
public sealed class AggregateResponse
{
    public DateTimeOffset From { get; set; }
    public DateTimeOffset To { get; set; }
    public int BucketSeconds { get; set; }
    public List<AggregateSeries> Series { get; set; } = new();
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
