using System.Globalization;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.Reporting;

public sealed class ReportDataSet
{
    public string ReportType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset WindowStartUtc { get; set; }
    public DateTimeOffset WindowEndUtc { get; set; }
    public DateTimeOffset GeneratedAtUtc { get; set; }
    public OeeSnapshot Oee { get; set; } = new();
    public ProductionSummaryData Production { get; set; } = new();
    public AlarmSummaryData AlarmSummary { get; set; } = new();
    public List<SensorStatisticData> SensorStatistics { get; set; } = new();
    public List<HourlyPerformanceData> HourlyPerformance { get; set; } = new();
    public List<AlarmEventData> AlarmEvents { get; set; } = new();
    public List<DowntimeData> Downtime { get; set; } = new();
}

public sealed class ProductionSummaryData
{
    public int ProducedParts { get; set; }
    public int GoodParts { get; set; }
    public int DefectiveParts { get; set; }
    public long SensorSamples { get; set; }
    public int ActiveTags { get; set; }
}

public sealed class SensorStatisticData
{
    public string TagId { get; set; } = string.Empty;
    public long Samples { get; set; }
    public double Minimum { get; set; }
    public double Average { get; set; }
    public double Maximum { get; set; }
    public DateTimeOffset FirstSampleUtc { get; set; }
    public DateTimeOffset LastSampleUtc { get; set; }
}

public sealed class HourlyPerformanceData
{
    public DateTimeOffset HourUtc { get; set; }
    public int ProducedParts { get; set; }
    public int GoodParts { get; set; }
    public double RunPercent { get; set; }
    public long Samples { get; set; }
}

public sealed class AlarmSummaryData
{
    public int Total { get; set; }
    public int Active { get; set; }
    public int Critical { get; set; }
    public int Warning { get; set; }
}

public sealed class AlarmEventData
{
    public long Id { get; set; }
    public string TagId { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public double TriggerValue { get; set; }
    public double ThresholdValue { get; set; }
    public DateTimeOffset TriggeredAtUtc { get; set; }
    public DateTimeOffset? ClearedAtUtc { get; set; }
}

public sealed class DowntimeData
{
    public string Reason { get; set; } = string.Empty;
    public double Minutes { get; set; }
    public string Source { get; set; } = string.Empty;
}

/// <summary>
/// Produces one consistent report snapshot from SensorData, alarm_events and the
/// shared OEE engine. All SQL is read-only and bounded for artifact generation.
/// </summary>
public sealed class ReportDataService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly IOeeSnapshotProvider _oeeSnapshotProvider;
    private readonly ReportingOptions _options;

    public ReportDataService(
        ISqliteConnectionFactory db,
        IOeeSnapshotProvider oeeSnapshotProvider,
        ReportingOptions options)
    {
        _db = db;
        _oeeSnapshotProvider = oeeSnapshotProvider;
        _options = options;
    }

    public async Task<ReportDataSet> CollectAsync(
        string reportType,
        double windowHours,
        CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(windowHours) || windowHours <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowHours));
        }

        var end = DateTimeOffset.UtcNow.ToUniversalTime();
        var start = end.AddHours(-windowHours);
        return await CollectRangeAsync(reportType, start, end, cancellationToken);
    }

    /// <summary>
    /// Collects every report section from one caller-owned SQLite read
    /// transaction. The explicit range also makes scheduled generation and
    /// consistency tests independent of wall-clock drift.
    /// </summary>
    public async Task<ReportDataSet> CollectRangeAsync(
        string reportType,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        start = start.ToUniversalTime();
        end = end.ToUniversalTime();
        if (end <= start)
        {
            throw new ArgumentException("Report window end must be later than its start.", nameof(end));
        }

        using var connection = _db.CreateConnection();
        // Deferred mode acquires the read snapshot on the first OEE query
        // without reserving the single SQLite writer slot for report work.
        using var transaction = connection.BeginTransaction(deferred: true);
        var hourlyRequests = BuildHourlyRequests(start, end);
        var oeeRequests = new List<OeeSnapshotRequest>(hourlyRequests.Count + 1)
        {
            new(start, end, IncludeDowntimeBreakdown: true),
        };
        oeeRequests.AddRange(hourlyRequests);
        var oeeSnapshots = await _oeeSnapshotProvider.CalculateRangesAsync(
            connection,
            transaction,
            oeeRequests,
            cancellationToken);
        if (oeeSnapshots.Count != oeeRequests.Count)
        {
            throw new InvalidOperationException("OEE batch request/result count mismatch.");
        }
        var snapshot = oeeSnapshots[0];

        var data = new ReportDataSet
        {
            ReportType = reportType,
            Title = ReportTypes.GetTitle(reportType),
            WindowStartUtc = start,
            WindowEndUtc = end,
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            Oee = snapshot,
        };

        data.Production = await LoadProductionSummaryAsync(
            connection, transaction, start, end, snapshot, cancellationToken);
        data.SensorStatistics = await LoadSensorStatisticsAsync(
            connection, transaction, start, end, cancellationToken);
        data.HourlyPerformance = await LoadHourlyPerformanceAsync(
            connection,
            transaction,
            start,
            end,
            hourlyRequests,
            oeeSnapshots.Skip(1).ToArray(),
            cancellationToken);
        data.AlarmSummary = await LoadAlarmSummaryAsync(
            connection, transaction, start, end, cancellationToken);
        data.AlarmEvents = await LoadAlarmEventsAsync(
            connection, transaction, start, end, cancellationToken);
        data.Downtime = await LoadAlarmDowntimeAsync(
            connection, transaction, start, end, cancellationToken);
        transaction.Commit();

        if (reportType == ReportTypes.OeeDowntime)
        {
            data.Downtime = snapshot.DowntimeBreakdown
                .OrderByDescending(item => item.Value)
                .Select(item => new DowntimeData
                {
                    Reason = item.Key,
                    Minutes = item.Value,
                    Source = "OEE engine",
                })
                .ToList();
        }

        if (data.Downtime.Count == 0 && snapshot.DowntimeMinutes > 0)
        {
            data.Downtime.Add(new DowntimeData
            {
                Reason = "Uncategorized machine downtime",
                Minutes = snapshot.DowntimeMinutes,
                Source = "OEE engine",
            });
        }

        data.Downtime = data.Downtime
            .Where(x => x.Minutes > 0)
            .OrderByDescending(x => x.Minutes)
            .Take(30)
            .ToList();

        return data;
    }

    private async Task<ProductionSummaryData> LoadProductionSummaryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        OeeSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT
                COUNT(*) AS SensorSamples,
                COUNT(DISTINCT TagId) AS ActiveTags
            FROM SensorData
            WHERE Quality = 0
              AND julianday(Timestamp) > julianday(@start)
              AND julianday(Timestamp) <= julianday(@end)
            """;
        AddWindowParameters(command, start, end);

        long sensorSamples = 0;
        var activeTags = 0;
        using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (await reader.ReadAsync(cancellationToken))
            {
                sensorSamples = reader.GetInt64(0);
                activeTags = reader.GetInt32(1);
            }
        }

        // The OEE snapshot is the authoritative production calculation for this
        // exact window. It already applies the configured line tag mappings,
        // good-quality filter, UTC ordering, planned calendar, and reset/jitter
        // semantics in one SQLite read transaction. Reusing it prevents the PDF
        // summary from drifting from the A/P/Q figures rendered beside it.
        var total = Math.Max(0, snapshot.TotalPartsProduced);
        var defective = Math.Clamp(snapshot.DefectiveParts, 0, total);

        return new ProductionSummaryData
        {
            SensorSamples = sensorSamples,
            ActiveTags = activeTags,
            ProducedParts = total,
            GoodParts = total - defective,
            DefectiveParts = defective,
        };
    }

    private async Task<List<SensorStatisticData>> LoadSensorStatisticsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT TagId, COUNT(*), MIN(Value), AVG(Value), MAX(Value),
                   MIN(julianday(Timestamp)), MAX(julianday(Timestamp))
            FROM SensorData
            WHERE Quality = 0
              AND julianday(Timestamp) > julianday(@start)
              AND julianday(Timestamp) <= julianday(@end)
            GROUP BY TagId
            ORDER BY COUNT(*) DESC, TagId
            LIMIT @limit
            """;
        AddWindowParameters(command, start, end);
        command.Parameters.AddWithValue("@limit", _options.MaxSensorSeries);

        var result = new List<SensorStatisticData>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new SensorStatisticData
            {
                TagId = reader.GetString(0),
                Samples = reader.GetInt64(1),
                Minimum = reader.GetDouble(2),
                Average = reader.GetDouble(3),
                Maximum = reader.GetDouble(4),
                FirstSampleUtc = FromJulianDay(reader.GetDouble(5)),
                LastSampleUtc = FromJulianDay(reader.GetDouble(6)),
            });
        }

        return result;
    }

    private async Task<List<HourlyPerformanceData>> LoadHourlyPerformanceAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        IReadOnlyList<OeeSnapshotRequest> hourlyRequests,
        IReadOnlyList<OeeSnapshot> hourlySnapshots,
        CancellationToken cancellationToken)
    {
        if (hourlyRequests.Count != hourlySnapshots.Count)
        {
            throw new InvalidOperationException("Hourly OEE request/result count mismatch.");
        }

        var sampleCounts = new Dictionary<DateTimeOffset, long>();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT strftime('%Y-%m-%dT%H:00:00Z', Timestamp) AS HourBucket,
                   COUNT(*) AS Samples
            FROM SensorData
            WHERE Quality = 0
              AND julianday(Timestamp) > julianday(@start)
              AND julianday(Timestamp) <= julianday(@end)
            GROUP BY HourBucket
            ORDER BY HourBucket
            """;
        AddWindowParameters(command, start, end);

        using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(0))
                {
                    sampleCounts[ParseTimestamp(reader.GetString(0))] = reader.GetInt64(1);
                }
            }
        }

        var result = new List<HourlyPerformanceData>(hourlyRequests.Count);
        for (var index = 0; index < hourlyRequests.Count; index++)
        {
            var request = hourlyRequests[index];
            var hour = FloorToUtcHour(request.StartUtc);
            var bucketSnapshot = hourlySnapshots[index];
            var produced = Math.Max(0, bucketSnapshot.TotalPartsProduced);
            var defective = Math.Clamp(bucketSnapshot.DefectiveParts, 0, produced);
            result.Add(new HourlyPerformanceData
            {
                HourUtc = hour,
                Samples = sampleCounts.GetValueOrDefault(hour),
                ProducedParts = produced,
                GoodParts = produced - defective,
                // Availability is the engine's duration-integrated run ratio
                // over fresh, known, planned state time. It intentionally is
                // not a ratio of unevenly sampled state rows.
                RunPercent = bucketSnapshot.AvailabilityPercent,
            });
        }

        return result;
    }

    private static List<OeeSnapshotRequest> BuildHourlyRequests(
        DateTimeOffset start,
        DateTimeOffset end)
    {
        var result = new List<OeeSnapshotRequest>();
        for (var hour = FloorToUtcHour(start); hour < end; hour = hour.AddHours(1))
        {
            var bucketStart = hour < start ? start : hour;
            var nextHour = hour.AddHours(1);
            var bucketEnd = nextHour > end ? end : nextHour;
            result.Add(new OeeSnapshotRequest(bucketStart, bucketEnd));
        }

        return result;
    }

    private static async Task<AlarmSummaryData> LoadAlarmSummaryAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT
                COUNT(*),
                COALESCE(SUM(CASE WHEN state IN ('ActiveUnack', 'ActiveAck') THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN severity = 'Critical' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN severity = 'Warning' THEN 1 ELSE 0 END), 0)
            FROM alarm_events
            WHERE julianday(triggered_at) > julianday(@start)
              AND julianday(triggered_at) <= julianday(@end)
            """;
        AddWindowParameters(command, start, end);
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return new AlarmSummaryData();
        return new AlarmSummaryData
        {
            Total = reader.GetInt32(0),
            Active = reader.GetInt32(1),
            Critical = reader.GetInt32(2),
            Warning = reader.GetInt32(3),
        };
    }

    private async Task<List<AlarmEventData>> LoadAlarmEventsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, tag_id, rule_name, severity, state, value_at_trigger,
                   threshold_value, triggered_at, cleared_at
            FROM alarm_events
            WHERE julianday(triggered_at) > julianday(@start)
              AND julianday(triggered_at) <= julianday(@end)
            ORDER BY julianday(triggered_at) DESC, id DESC
            LIMIT @limit
            """;
        AddWindowParameters(command, start, end);
        command.Parameters.AddWithValue("@limit", _options.MaxAlarmRows);

        var result = new List<AlarmEventData>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new AlarmEventData
            {
                Id = reader.GetInt64(0),
                TagId = reader.GetString(1),
                RuleName = reader.GetString(2),
                Severity = reader.GetString(3),
                State = reader.GetString(4),
                TriggerValue = reader.GetDouble(5),
                ThresholdValue = reader.GetDouble(6),
                TriggeredAtUtc = ParseTimestamp(reader.GetString(7)),
                ClearedAtUtc = reader.IsDBNull(8) ? null : ParseTimestamp(reader.GetString(8)),
            });
        }

        return result;
    }

    private static async Task<List<DowntimeData>> LoadAlarmDowntimeAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT
                CASE WHEN trim(rule_name) = '' THEN tag_id ELSE rule_name END AS Reason,
                SUM(MAX(0,
                    (julianday(COALESCE(cleared_at, @end)) -
                     julianday(CASE WHEN julianday(triggered_at) < julianday(@start)
                                    THEN @start ELSE triggered_at END)) * 1440.0
                )) AS Minutes
            FROM alarm_events
            WHERE julianday(triggered_at) <= julianday(@end)
              AND (cleared_at IS NULL OR julianday(cleared_at) >= julianday(@start))
            GROUP BY CASE WHEN trim(rule_name) = '' THEN tag_id ELSE rule_name END
            ORDER BY Minutes DESC
            LIMIT 20
            """;
        AddWindowParameters(command, start, end);

        var result = new List<DowntimeData>();
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new DowntimeData
            {
                Reason = reader.GetString(0),
                Minutes = reader.IsDBNull(1) ? 0 : Math.Round(reader.GetDouble(1), 1),
                Source = "Alarm events",
            });
        }

        return result;
    }

    private static DateTimeOffset FloorToUtcHour(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }

    private static DateTimeOffset FromJulianDay(double value) =>
        DateTimeOffset.UnixEpoch.AddDays(value - 2440587.5).ToUniversalTime();

    private static void AddWindowParameters(
        SqliteCommand command,
        DateTimeOffset start,
        DateTimeOffset end)
    {
        command.Parameters.AddWithValue("@start", ReportingValueCodec.ToIso(start));
        command.Parameters.AddWithValue("@end", ReportingValueCodec.ToIso(end));
    }

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}
