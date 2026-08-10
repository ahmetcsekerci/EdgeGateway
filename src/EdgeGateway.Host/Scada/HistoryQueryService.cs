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

    /// <summary>One export request may include at most this many distinct tags.</summary>
    public const int MaxExportTags = 32;

    /// <summary>Maximum accepted tag identifier length for an export request.</summary>
    public const int MaxExportTagIdLength = 256;

    /// <summary>Global row cap across every tag in one raw historian export.</summary>
    public const int MaxExportRows = 200_000;

    /// <summary>Maximum time span accepted by the raw historian export.</summary>
    public static readonly TimeSpan MaxExportWindow = TimeSpan.FromDays(31);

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
    /// Counts matching export rows, stopping after the global limit is exceeded.
    /// The capped probe keeps validation work bounded even for a very dense range.
    /// </summary>
    public async Task<int> CountRawHistoryRowsAsync(
        IReadOnlyCollection<string> tagIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        var normalizedTags = ValidateExportRequest(tagIds, from, to);
        using var conn = _db.CreateConnection();
        await conn.OpenAsync(ct);
        using var cmd = conn.CreateCommand();
        var tagParameters = AddExportParameters(cmd, normalizedTags, from, to);
        cmd.CommandText = $"""
            SELECT COUNT(*)
            FROM (
                SELECT 1
                FROM SensorData
                WHERE TagId IN ({tagParameters})
                  AND Timestamp >= @From
                  AND Timestamp <= @To
                LIMIT @ProbeLimit
            )
            """;
        cmd.Parameters.AddWithValue("@ProbeLimit", MaxExportRows + 1);

        var scalar = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Streams raw telemetry data to a CSV destination without buffering the export
    /// in process memory. Rows are globally capped across all requested tags.
    /// Columns: TagId, Timestamp (ISO 8601), Value, Quality.
    /// </summary>
    public async Task WriteRawHistoryCsvAsync(
        Stream destination,
        IReadOnlyCollection<string> tagIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The CSV destination must be writable.", nameof(destination));
        }

        var normalizedTags = ValidateExportRequest(tagIds, from, to);
        using var conn = _db.CreateConnection();
        await conn.OpenAsync(ct);
        using var cmd = conn.CreateCommand();
        var tagParameters = AddExportParameters(cmd, normalizedTags, from, to);
        cmd.CommandText = $"""
            SELECT TagId, Timestamp, Value, Quality
            FROM SensorData
            WHERE TagId IN ({tagParameters})
              AND Timestamp >= @From
              AND Timestamp <= @To
            ORDER BY TagId ASC, Timestamp ASC
            LIMIT @MaxRows
            """;
        cmd.Parameters.AddWithValue("@MaxRows", MaxExportRows);

        await using var writer = new StreamWriter(
            destination,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            bufferSize: 64 * 1024,
            leaveOpen: true);
        await writer.WriteLineAsync(
            "TagId,Timestamp,Value,Quality".AsMemory(), ct);

        var exportedRows = 0;
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var line = new StringBuilder(capacity: 128)
                .Append(EscapeCsvField(reader.GetString(0))).Append(',')
                .Append(EscapeCsvField(reader.GetString(1))).Append(',')
                .Append(reader.GetDouble(2).ToString("G", CultureInfo.InvariantCulture)).Append(',')
                .Append(EscapeCsvField(reader.IsDBNull(3) ? string.Empty : reader.GetString(3)))
                .ToString();
            await writer.WriteLineAsync(line.AsMemory(), ct);
            exportedRows++;
        }

        await writer.FlushAsync(ct);

        _logger.LogInformation(
            "Raw history CSV streamed: {RowCount} rows across {TagCount} tags, {From}..{To}",
            exportedRows, normalizedTags.Length, from, to);
    }

    /// <summary>
    /// Compatibility wrapper for callers that explicitly need an in-memory result.
    /// The same global request and row caps apply; HTTP exports use the streaming API.
    /// </summary>
    public async Task<byte[]> ExportRawHistoryCsvAsync(
        string[] tagIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        await using var buffer = new MemoryStream();
        await WriteRawHistoryCsvAsync(buffer, tagIds, from, to, ct);
        return buffer.ToArray();
    }

    private static string AddExportParameters(
        Microsoft.Data.Sqlite.SqliteCommand cmd,
        IReadOnlyList<string> tagIds,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        var parameterNames = new string[tagIds.Count];
        for (var index = 0; index < tagIds.Count; index++)
        {
            var parameterName = $"@Tag{index}";
            parameterNames[index] = parameterName;
            cmd.Parameters.AddWithValue(parameterName, tagIds[index]);
        }

        cmd.Parameters.AddWithValue(
            "@From", from.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue(
            "@To", to.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        return string.Join(',', parameterNames);
    }

    private static string[] ValidateExportRequest(
        IReadOnlyCollection<string> tagIds,
        DateTimeOffset from,
        DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(tagIds);
        var normalizedTags = tagIds
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (normalizedTags.Length == 0 || normalizedTags.Length > MaxExportTags)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tagIds), $"Historian exports require 1 to {MaxExportTags} distinct tags.");
        }
        if (normalizedTags.Any(tag => tag.Length > MaxExportTagIdLength))
        {
            throw new ArgumentOutOfRangeException(
                nameof(tagIds), $"Tag identifiers may not exceed {MaxExportTagIdLength} characters.");
        }
        if (from >= to || to - from > MaxExportWindow)
        {
            throw new ArgumentOutOfRangeException(
                nameof(from), $"Historian export windows must be positive and at most {MaxExportWindow.TotalDays:0} days.");
        }

        return normalizedTags;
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
