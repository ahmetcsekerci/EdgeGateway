using System.Collections.Concurrent;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Statistical time-series anomaly detector using Modified Z-Score (MAD-based).
///
/// Phase 5.1 — Predictive maintenance: continuously scores incoming tag values
/// against a rolling window and raises anomaly events when values deviate
/// significantly from the expected distribution.
///
/// Algorithm: Modified Z-Score = 0.6745 * (x - median) / MAD
///   where MAD = median(|x_i - median|)
///
/// Thresholds:
///   |Mi| > 3.5 → outlier (anomaly)
///   |Mi| > 2.5 → warning
///
/// This is a lightweight, online-capable detector — no offline training required.
/// A sliding window of recent values is maintained per tag.
/// </summary>
public sealed class AiAnomalyDetector
{
    /// <summary>Modified Z-Score threshold for anomaly flagging.</summary>
    private const double AnomalyThreshold = 3.5;

    /// <summary>Modified Z-Score threshold for warning (sub-anomaly).</summary>
    private const double WarningThreshold = 2.5;

    /// <summary>Minimum samples before scoring begins.</summary>
    private const int MinWindowSize = 15;

    /// <summary>Maximum rolling window size per tag.</summary>
    private const int MaxWindowSize = 300;

    /// <summary>Tags with fewer than this many data points are not scored.</summary>
    private const int MinDataPoints = 10;

    private readonly ConcurrentDictionary<string, RollingWindow> _windows = new();
    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger<AiAnomalyDetector> _logger;

    public AiAnomalyDetector(ISqliteConnectionFactory db, ILogger<AiAnomalyDetector> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Feed a new tag value into the detector and return an anomaly score.
    /// Thread-safe; each tag-id has its own rolling window.
    /// </summary>
    public AnomalyResult Score(string tagId, double value, DateTimeOffset timestamp)
    {
        var window = _windows.GetOrAdd(tagId, _ => new RollingWindow(MaxWindowSize));
        window.Push(value);

        if (window.Count < MinWindowSize)
        {
            return new AnomalyResult
            {
                TagId = tagId,
                Timestamp = timestamp,
                Value = value,
                IsAnomaly = false,
                IsWarning = false,
                ModifiedZScore = null,
                Median = null,
                Mad = null,
                SampleCount = window.Count,
            };
        }

        var median = window.Median();
        var mad = window.MedianAbsoluteDeviation(median);

        // MAD sıfırsa (tüm değerler aynı) — anomali mümkün değil.
        if (mad < 1e-9)
        {
            return new AnomalyResult
            {
                TagId = tagId,
                Timestamp = timestamp,
                Value = value,
                IsAnomaly = false,
                IsWarning = false,
                ModifiedZScore = 0,
                Median = median,
                Mad = 0,
                SampleCount = window.Count,
            };
        }

        var mz = 0.6745 * (value - median) / mad;
        var absMz = Math.Abs(mz);

        return new AnomalyResult
        {
            TagId = tagId,
            Timestamp = timestamp,
            Value = value,
            IsAnomaly = absMz >= AnomalyThreshold,
            IsWarning = absMz >= WarningThreshold && absMz < AnomalyThreshold,
            ModifiedZScore = Math.Round(mz, 3),
            Median = median,
            Mad = mad,
            SampleCount = window.Count,
        };
    }

    /// <summary>
    /// Batch-score a recent history window for the given tag.
    /// Loads the last N points from the database, warms the window, and scores the latest value.
    /// </summary>
    public async Task<AnomalyResult> ScoreWithHistoryAsync(
        string tagId,
        double currentValue,
        DateTimeOffset timestamp,
        int lookbackPoints = 100,
        CancellationToken ct = default)
    {
        // Ensure a warm window from historical data.
        var window = _windows.GetOrAdd(tagId, _ => new RollingWindow(MaxWindowSize));

        if (window.Count < MinWindowSize)
        {
            try
            {
                using var conn = _db.CreateConnection();
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    SELECT Value FROM SensorData
                    WHERE TagId = @TagId
                    ORDER BY Timestamp DESC
                    LIMIT @Limit
                    """;
                cmd.Parameters.AddWithValue("@TagId", tagId);
                cmd.Parameters.AddWithValue("@Limit", lookbackPoints);

                using var reader = await cmd.ExecuteReaderAsync(ct);
                var history = new List<double>();
                while (await reader.ReadAsync(ct))
                {
                    if (!reader.IsDBNull(0) && double.TryParse(reader[0].ToString(), out var v))
                    {
                        history.Add(v);
                    }
                }

                // Push in chronological order (reversed from DESC).
                for (int i = history.Count - 1; i >= 0; i--)
                {
                    window.Push(history[i]);
                }

                _logger.LogDebug(
                    "Anomaly detector warmup: {TagId} — {Count} historical points loaded.",
                    tagId, history.Count);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to warm anomaly window for tag {TagId}.", tagId);
            }
        }

        return Score(tagId, currentValue, timestamp);
    }

    /// <summary>
    /// Returns the current rolling-window statistics for a tag.
    /// </summary>
    public WindowStats? GetStats(string tagId)
    {
        if (_windows.TryGetValue(tagId, out var window) && window.Count >= MinWindowSize)
        {
            var median = window.Median();
            return new WindowStats
            {
                TagId = tagId,
                SampleCount = window.Count,
                Median = median,
                Mad = window.MedianAbsoluteDeviation(median),
                Min = window.Min(),
                Max = window.Max(),
                Mean = window.Mean(),
                StdDev = window.StdDev(),
            };
        }

        return null;
    }

    /// <summary>
    /// Analyze a tag's recent history (last <paramref name="limit"/> points) with
    /// classic mean/standard-deviation Z-Score. Flags every point whose |Z| exceeds
    /// the anomaly threshold. Powers the AI Ops anomaly chart (Phase 4).
    /// </summary>
    public async Task<AnomalyAnalysis> AnalyzeHistoryAsync(
        string tagId, int limit = 100, CancellationToken ct = default)
    {
        const double anomalyZ = 3.0;
        const double warningZ = 2.0;

        var raw = new List<(DateTimeOffset ts, double value)>();
        try
        {
            using var conn = _db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT Timestamp, Value FROM SensorData
                WHERE TagId = @TagId
                ORDER BY Timestamp DESC
                LIMIT @Limit
                """;
            cmd.Parameters.AddWithValue("@TagId", tagId);
            cmd.Parameters.AddWithValue("@Limit", Math.Clamp(limit, 10, 1000));

            using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(1)) continue;
                var value = reader.GetDouble(1);
                var ts = reader.IsDBNull(0)
                    ? DateTimeOffset.UtcNow
                    : (DateTimeOffset.TryParse(reader.GetString(0), out var parsed) ? parsed : DateTimeOffset.UtcNow);
                raw.Add((ts, value));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Anomaly history load failed for tag {TagId}.", tagId);
        }

        // Chronological order (query was DESC).
        raw.Reverse();

        var analysis = new AnomalyAnalysis
        {
            TagId = tagId,
            SampleCount = raw.Count,
            ThresholdZ = anomalyZ,
        };

        if (raw.Count < 2)
        {
            analysis.Explanation = raw.Count == 0
                ? $"No historical telemetry found for '{tagId}'. Anomaly analysis needs stored samples."
                : $"Only {raw.Count} sample stored for '{tagId}' — not enough to compute a distribution.";
            return analysis;
        }

        var values = raw.Select(r => r.value).ToArray();
        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1);
        var stdDev = Math.Sqrt(variance);

        analysis.Mean = Math.Round(mean, 4);
        analysis.StdDev = Math.Round(stdDev, 4);
        analysis.Min = values.Min();
        analysis.Max = values.Max();

        foreach (var (ts, value) in raw)
        {
            var z = stdDev > 1e-9 ? (value - mean) / stdDev : 0.0;
            var absZ = Math.Abs(z);
            var isAnomaly = absZ >= anomalyZ;
            var isWarning = !isAnomaly && absZ >= warningZ;
            if (isAnomaly) analysis.AnomalyCount++;
            else if (isWarning) analysis.WarningCount++;

            analysis.Points.Add(new AnomalyPoint
            {
                Timestamp = ts.ToString("O"),
                Value = value,
                ZScore = Math.Round(z, 3),
                IsAnomaly = isAnomaly,
                IsWarning = isWarning,
            });
        }

        analysis.Explanation = BuildHeuristicExplanation(analysis);
        return analysis;
    }

    private static string BuildHeuristicExplanation(AnomalyAnalysis a)
    {
        if (a.StdDev < 1e-9)
            return $"'{a.TagId}' held a constant value of {a.Mean} across {a.SampleCount} samples — no variation, no anomalies.";

        if (a.AnomalyCount == 0 && a.WarningCount == 0)
            return $"Across {a.SampleCount} samples, '{a.TagId}' stayed within ±3σ of its mean ({a.Mean}, σ={a.StdDev}). " +
                   $"The signal is statistically stable — no anomalies detected.";

        var worst = a.Points.OrderByDescending(p => Math.Abs(p.ZScore)).First();
        return $"Detected {a.AnomalyCount} anomaly(ies) and {a.WarningCount} warning(s) in {a.SampleCount} samples of '{a.TagId}'. " +
               $"Mean={a.Mean}, σ={a.StdDev}, range [{a.Min}, {a.Max}]. " +
               $"The most extreme reading was {worst.Value} (Z={worst.ZScore:0.0}), deviating far beyond the expected band — " +
               $"a likely sensor fault or genuine process excursion warranting inspection.";
    }

    /// <summary>
    /// Warm all windows from the database using the last N tags that have data.
    /// Called once on startup.
    /// </summary>
    public async Task WarmAllAsync(int lookbackPoints = 100, CancellationToken ct = default)
    {
        try
        {
            using var conn = _db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT DISTINCT TagId FROM SensorData ORDER BY TagId
                """;

            using var reader = await cmd.ExecuteReaderAsync(ct);
            var tagIds = new List<string>();
            while (await reader.ReadAsync(ct))
            {
                if (!reader.IsDBNull(0))
                {
                    tagIds.Add(reader.GetString(0));
                }
            }

            reader.Close();

            foreach (var id in tagIds.Take(50)) // Limit to prevent startup storm.
            {
                var window = _windows.GetOrAdd(id, _ => new RollingWindow(MaxWindowSize));
                using var hCmd = conn.CreateCommand();
                hCmd.CommandText = """
                    SELECT Value FROM SensorData
                    WHERE TagId = @TagId
                    ORDER BY Timestamp DESC
                    LIMIT @Limit
                    """;
                hCmd.Parameters.AddWithValue("@TagId", id);
                hCmd.Parameters.AddWithValue("@Limit", lookbackPoints);

                using var hReader = await hCmd.ExecuteReaderAsync(ct);
                var history = new List<double>();
                while (await hReader.ReadAsync(ct))
                {
                    if (!hReader.IsDBNull(0) && double.TryParse(hReader[0].ToString(), out var v))
                    {
                        history.Add(v);
                    }
                }

                for (int i = history.Count - 1; i >= 0; i--)
                {
                    window.Push(history[i]);
                }
            }

            _logger.LogInformation(
                "Anomaly detector warmed {TagCount} tag windows.", _windows.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Anomaly detector warmup failed (will warm online).");
        }
    }

    /// <summary>
    /// Thread-safe rolling window for a single tag.
    /// Uses a circular buffer to avoid allocation churn.
    /// </summary>
    private sealed class RollingWindow
    {
        private readonly double[] _buffer;
        private int _head;
        private int _count;

        public RollingWindow(int capacity)
        {
            _buffer = new double[capacity];
            _head = 0;
            _count = 0;
        }

        public int Count => _count;

        public void Push(double value)
        {
            lock (_buffer)
            {
                _buffer[_head] = value;
                _head = (_head + 1) % _buffer.Length;
                if (_count < _buffer.Length) _count++;
            }
        }

        public double Median()
        {
            lock (_buffer)
            {
                if (_count == 0) return 0;
                var copy = new double[_count];
                Array.Copy(_buffer, 0, copy, 0, _count);
                Array.Sort(copy);
                var mid = _count / 2;
                return _count % 2 == 0
                    ? (copy[mid - 1] + copy[mid]) / 2.0
                    : copy[mid];
            }
        }

        public double MedianAbsoluteDeviation(double median)
        {
            lock (_buffer)
            {
                if (_count == 0) return 0;
                var devs = new double[_count];
                for (int i = 0; i < _count; i++)
                {
                    devs[i] = Math.Abs(_buffer[i] - median);
                }

                Array.Sort(devs);
                var mid = _count / 2;
                return _count % 2 == 0
                    ? (devs[mid - 1] + devs[mid]) / 2.0
                    : devs[mid];
            }
        }

        public double Min()
        {
            lock (_buffer)
            {
                if (_count == 0) return 0;
                var min = _buffer[0];
                for (int i = 1; i < _count; i++)
                    if (_buffer[i] < min) min = _buffer[i];
                return min;
            }
        }

        public double Max()
        {
            lock (_buffer)
            {
                if (_count == 0) return 0;
                var max = _buffer[0];
                for (int i = 1; i < _count; i++)
                    if (_buffer[i] > max) max = _buffer[i];
                return max;
            }
        }

        public double Mean()
        {
            lock (_buffer)
            {
                if (_count == 0) return 0;
                var sum = 0.0;
                for (int i = 0; i < _count; i++) sum += _buffer[i];
                return sum / _count;
            }
        }

        public double StdDev()
        {
            lock (_buffer)
            {
                if (_count < 2) return 0;
                var mean = Mean();
                var sumSq = 0.0;
                for (int i = 0; i < _count; i++)
                {
                    var d = _buffer[i] - mean;
                    sumSq += d * d;
                }

                return Math.Sqrt(sumSq / (_count - 1));
            }
        }
    }
}

/// <summary>Result of an anomaly detection scoring pass.</summary>
public sealed class AnomalyResult
{
    public string TagId { get; init; } = string.Empty;
    public DateTimeOffset Timestamp { get; init; }
    public double Value { get; init; }

    /// <summary>True if Modified Z-Score exceeds 3.5 (strong outlier).</summary>
    public bool IsAnomaly { get; init; }

    /// <summary>True if Modified Z-Score between 2.5 and 3.5 (warning).</summary>
    public bool IsWarning { get; init; }

    /// <summary>Modified Z-Score (0.6745 * (x - median) / MAD).</summary>
    public double? ModifiedZScore { get; init; }

    public double? Median { get; init; }
    public double? Mad { get; init; }
    public int SampleCount { get; init; }
}

/// <summary>Current rolling-window statistical summary for a tag.</summary>
public sealed class WindowStats
{
    public string TagId { get; init; } = string.Empty;
    public int SampleCount { get; init; }
    public double Median { get; init; }
    public double Mad { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double Mean { get; init; }
    public double StdDev { get; init; }

    /// <summary>Coefficient of variation (std / mean) — measure of relative dispersion.</summary>
    public double Cv => Math.Abs(Mean) > 1e-9 ? StdDev / Math.Abs(Mean) : 0;
}

/// <summary>Full history anomaly analysis for a tag (Phase 4 — AI Ops chart).</summary>
public sealed class AnomalyAnalysis
{
    public string TagId { get; set; } = string.Empty;
    public int SampleCount { get; set; }
    public double Mean { get; set; }
    public double StdDev { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }

    /// <summary>|Z| threshold used to flag anomalies (3.0).</summary>
    public double ThresholdZ { get; set; }
    public int AnomalyCount { get; set; }
    public int WarningCount { get; set; }
    public List<AnomalyPoint> Points { get; set; } = new();

    /// <summary>AI/heuristic narrative summarizing the deviation.</summary>
    public string Explanation { get; set; } = string.Empty;

    /// <summary>Engine that produced the explanation: "deepseek" | "heuristic".</summary>
    public string Engine { get; set; } = "heuristic";
}

/// <summary>One analyzed telemetry point with its standard Z-Score.</summary>
public sealed class AnomalyPoint
{
    public string Timestamp { get; set; } = string.Empty;
    public double Value { get; set; }
    public double ZScore { get; set; }
    public bool IsAnomaly { get; set; }
    public bool IsWarning { get; set; }
}

/// <summary>
/// Startup bootstrap for the AI Anomaly Detector — warms rolling windows from
/// historical telemetry on application start.
/// </summary>
public sealed class AiAnomalyBootstrap : BackgroundService
{
    private readonly AiAnomalyDetector _detector;
    private readonly ILogger<AiAnomalyBootstrap> _logger;

    public AiAnomalyBootstrap(
        AiAnomalyDetector detector,
        ILogger<AiAnomalyBootstrap> logger)
    {
        _detector = detector;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        try
        {
            await _detector.WarmAllAsync(lookbackPoints: 100, ct: stoppingToken);
            _logger.LogInformation("AI anomaly detector windows warmed successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AI anomaly detector warmup failed on startup.");
        }
    }
}