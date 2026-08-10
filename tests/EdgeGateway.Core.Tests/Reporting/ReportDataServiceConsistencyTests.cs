using EdgeGateway.Core.Models;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Infrastructure.Sqlite;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests.Reporting;

public sealed class ReportDataServiceConsistencyTests : IDisposable
{
    private const string TotalTag = "Plant.Line.Custom.Total";
    private const string GoodTag = "Plant.Line.Custom.Good";
    private const string DefectiveTag = "Plant.Line.Custom.Defective";
    private const string StateTag = "Plant.Line.Custom.Running";
    private const string IdealCycleTag = "Plant.Line.Custom.IdealCycle";

    private readonly string _directory;
    private readonly SqliteConnectionFactory _factory;
    private readonly OeeOptions _oeeOptions;

    public ReportDataServiceConsistencyTests()
    {
        _directory = Path.Combine(
            Path.GetTempPath(),
            "edgegateway-report-data",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={Path.Combine(_directory, "report-data.db")}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
        _oeeOptions = new OeeOptions
        {
            MachineStateTagIds = [StateTag],
            TotalPartsTagIds = [TotalTag],
            GoodPartsTagIds = [GoodTag],
            DefectivePartsTagIds = [DefectiveTag],
            IdealCycleTimeTagIds = [IdealCycleTag],
            DefaultIdealCycleTimeSeconds = 60,
            StateStaleAfterSeconds = 7200,
            CounterResetMinimumDrop = 10,
            CounterResetDropRatio = 0.5,
            CounterResetNearZero = 5,
        };

        CreateSchema();
    }

    [Fact]
    public async Task CollectAsync_UsesOeeMappingsQualityAndCounterSemanticsOnUtcTimeline()
    {
        var now = DateTimeOffset.UtcNow;
        var first = now.AddMinutes(-110);
        var jitter = now.AddMinutes(-90);
        var reset = now.AddMinutes(-70);
        var badQuality = now.AddMinutes(-50);
        var last = now.AddMinutes(-30);

        InsertSensor(TotalTag, first.ToOffset(TimeSpan.FromHours(14)), 100, Quality.Good);
        InsertSensor(TotalTag, jitter.ToOffset(TimeSpan.FromHours(-12)), 99, Quality.Good);
        InsertSensor(TotalTag, reset.ToOffset(TimeSpan.FromHours(9)), 2, Quality.Good);
        InsertSensor(TotalTag, badQuality.ToOffset(TimeSpan.FromHours(-10)), 5000, Quality.Bad);
        InsertSensor(TotalTag, last.ToOffset(TimeSpan.FromHours(3)), 12, Quality.Good);

        InsertSensor(GoodTag, first.ToOffset(TimeSpan.FromHours(-11)), 90, Quality.Good);
        InsertSensor(GoodTag, jitter.ToOffset(TimeSpan.FromHours(13)), 89, Quality.Good);
        InsertSensor(GoodTag, reset.ToOffset(TimeSpan.FromHours(-8)), 1, Quality.Good);
        InsertSensor(GoodTag, badQuality.ToOffset(TimeSpan.FromHours(12)), 4000, Quality.Bad);
        InsertSensor(GoodTag, last.ToOffset(TimeSpan.FromHours(-4)), 11, Quality.Good);

        InsertSensor(DefectiveTag, first, 10, Quality.Good);
        InsertSensor(DefectiveTag, reset, 0, Quality.Good);
        InsertSensor(DefectiveTag, last, 1, Quality.Good);
        InsertSensor(StateTag, first, 1, Quality.Good);
        InsertSensor(StateTag, last, 1, Quality.Good);
        InsertSensor(IdealCycleTag, first, 60, Quality.Good);

        // A legacy default tag must not override the explicitly configured line mapping.
        InsertSensor("total_parts", first, 0, Quality.Good);
        InsertSensor("total_parts", last, 1000, Quality.Good);

        var configuredOptions = Options.Create(_oeeOptions);
        var oee = new OeeEngine(_factory, configuredOptions);
        var service = new ReportDataService(
            _factory,
            oee,
            new ReportingOptions());

        var report = await service.CollectAsync(ReportTypes.DailyProductionSummary, 2);

        Assert.Equal(12, report.Production.ProducedParts);
        Assert.Equal(11, report.Production.GoodParts);
        Assert.Equal(1, report.Production.DefectiveParts);
        Assert.Equal(report.Oee.TotalPartsProduced, report.Production.ProducedParts);
        Assert.Equal(report.Oee.DefectiveParts, report.Production.DefectiveParts);
        Assert.Equal(report.WindowStartUtc.UtcDateTime, report.Oee.WindowStartUtc);
        Assert.Equal(report.WindowEndUtc.UtcDateTime, report.Oee.WindowEndUtc);
        Assert.Equal(12, report.HourlyPerformance.Sum(bucket => bucket.ProducedParts));
        Assert.Equal(11, report.HourlyPerformance.Sum(bucket => bucket.GoodParts));

        var totalStatistics = Assert.Single(
            report.SensorStatistics,
            statistic => statistic.TagId == TotalTag);
        Assert.Equal(4, totalStatistics.Samples);
        Assert.Equal(100, totalStatistics.Maximum);
        Assert.InRange(
            Math.Abs((totalStatistics.FirstSampleUtc - first).TotalMilliseconds),
            0,
            1);
        Assert.InRange(
            Math.Abs((totalStatistics.LastSampleUtc - last).TotalMilliseconds),
            0,
            1);
    }

    [Fact]
    public async Task CollectRangeAsync_HourlyRowsHonorShiftBreaksOffShiftAndRecipeChanges()
    {
        var start = DateTimeOffset.Parse("2026-01-05T05:00:00Z");
        var shiftStart = start.AddHours(1);
        var shiftEnd = shiftStart.AddHours(1);
        var end = start.AddHours(3);
        _oeeOptions.SiteTimeZone = "UTC";
        _oeeOptions.Shifts =
        [
            new OeeShiftDefinition
            {
                Name = "Day",
                StartLocalTime = "06:00",
                DurationMinutes = 60,
                DaysOfWeek = ["Monday"],
                PlannedBreaks =
                [
                    new OeeScheduleInterval { StartOffsetMinutes = 20, DurationMinutes = 10 },
                ],
            },
        ];

        InsertSensor(StateTag, start, 1, Quality.Good);
        InsertSensor(StateTag, shiftStart, 1, Quality.Good);
        InsertSensor(StateTag, shiftStart.AddMinutes(20), 0, Quality.Good);
        InsertSensor(StateTag, shiftStart.AddMinutes(30), 1, Quality.Good);
        InsertSensor(StateTag, shiftEnd, 1, Quality.Good);
        InsertSensor(StateTag, end, 1, Quality.Good);
        InsertSensor(TotalTag, start, 0, Quality.Good);
        InsertSensor(TotalTag, shiftStart, 100, Quality.Good);
        InsertSensor(TotalTag, shiftStart.AddMinutes(20), 120, Quality.Good);
        InsertSensor(TotalTag, shiftStart.AddMinutes(30), 120, Quality.Good);
        InsertSensor(TotalTag, shiftEnd, 180, Quality.Good);
        InsertSensor(TotalTag, shiftEnd.AddMinutes(30), 300, Quality.Good);
        InsertSensor(GoodTag, start, 0, Quality.Good);
        InsertSensor(GoodTag, shiftStart, 100, Quality.Good);
        InsertSensor(GoodTag, shiftStart.AddMinutes(20), 120, Quality.Good);
        InsertSensor(GoodTag, shiftStart.AddMinutes(30), 120, Quality.Good);
        InsertSensor(GoodTag, shiftEnd, 180, Quality.Good);
        InsertSensor(GoodTag, shiftEnd.AddMinutes(30), 300, Quality.Good);
        InsertSensor(IdealCycleTag, shiftStart, 60, Quality.Good);
        InsertSensor(IdealCycleTag, shiftStart.AddMinutes(30), 30, Quality.Good);

        var configuredOptions = Options.Create(_oeeOptions);
        var engine = new OeeEngine(_factory, configuredOptions);
        var service = new ReportDataService(_factory, engine, new ReportingOptions());

        var report = await service.CollectRangeAsync(
            ReportTypes.ShiftPerformance,
            start,
            end);

        Assert.Equal(80, report.Oee.TotalPartsProduced);
        Assert.Equal(80, report.Production.ProducedParts);
        Assert.Equal(50, report.Oee.PlannedProductionMinutes, 2);
        Assert.Equal(50, report.Oee.ActualRunMinutes, 2);
        Assert.Equal(100, report.Oee.PerformancePercent, 2);
        Assert.Equal(report.Oee.TotalPartsProduced, report.HourlyPerformance.Sum(row => row.ProducedParts));
        Assert.Equal(report.Production.GoodParts, report.HourlyPerformance.Sum(row => row.GoodParts));

        Assert.Equal(3, report.HourlyPerformance.Count);
        Assert.Equal(0, report.HourlyPerformance[0].ProducedParts);
        Assert.Equal(0, report.HourlyPerformance[0].RunPercent, 2);
        Assert.Equal(80, report.HourlyPerformance[1].ProducedParts);
        Assert.Equal(100, report.HourlyPerformance[1].RunPercent, 2);
        Assert.Equal(0, report.HourlyPerformance[2].ProducedParts);
        Assert.Equal(0, report.HourlyPerformance[2].RunPercent, 2);
    }

    [Fact]
    public async Task CollectRangeAsync_KeepsAllSectionsOnTheInitialSqliteSnapshot()
    {
        var start = DateTimeOffset.Parse("2026-01-05T06:00:00Z");
        var end = start.AddHours(1);
        InsertSensor(StateTag, start, 1, Quality.Good);
        InsertSensor(StateTag, end.AddMinutes(-2), 1, Quality.Good);
        InsertSensor(TotalTag, start, 0, Quality.Good);
        InsertSensor(TotalTag, end.AddMinutes(-2), 10, Quality.Good);
        InsertSensor(GoodTag, start, 0, Quality.Good);
        InsertSensor(GoodTag, end.AddMinutes(-2), 10, Quality.Good);
        InsertSensor(IdealCycleTag, start, 60, Quality.Good);

        var options = Options.Create(_oeeOptions);
        var engine = new OeeEngine(_factory, options);
        using var mutationConnection = _factory.CreateConnection();
        var provider = new MutatingSnapshotProvider(
            engine,
            () => InsertSensor(
                mutationConnection,
                TotalTag,
                end.AddMinutes(-1),
                1000,
                Quality.Good));
        var service = new ReportDataService(_factory, provider, new ReportingOptions());

        var report = await service.CollectRangeAsync(
            ReportTypes.DailyProductionSummary,
            start,
            end);

        Assert.True(provider.Mutated);
        Assert.Equal(10, report.Oee.TotalPartsProduced);
        Assert.Equal(10, report.Production.ProducedParts);
        Assert.Equal(10, report.HourlyPerformance.Sum(row => row.ProducedParts));
        var totalStatistics = Assert.Single(
            report.SensorStatistics,
            statistic => statistic.TagId == TotalTag);
        Assert.Equal(1, totalStatistics.Samples);

        using var connection = _factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM SensorData WHERE TagId = @TagId;";
        command.Parameters.AddWithValue("@TagId", TotalTag);
        Assert.Equal(3L, (long)command.ExecuteScalar()!);
    }

    private sealed class MutatingSnapshotProvider : IOeeSnapshotProvider
    {
        private readonly IOeeSnapshotProvider _inner;
        private readonly Action _mutate;
        private int _calls;

        public MutatingSnapshotProvider(IOeeSnapshotProvider inner, Action mutate)
        {
            _inner = inner;
            _mutate = mutate;
        }

        public bool Mutated { get; private set; }

        public async Task<OeeSnapshot> CalculateRangeAsync(
            DbConnection connection,
            DbTransaction transaction,
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            bool includeDowntimeBreakdown,
            CancellationToken cancellationToken = default)
        {
            var snapshot = await _inner.CalculateRangeAsync(
                connection,
                transaction,
                startUtc,
                endUtc,
                includeDowntimeBreakdown,
                cancellationToken);
            MutateOnce();
            return snapshot;
        }

        public async Task<IReadOnlyList<OeeSnapshot>> CalculateRangesAsync(
            DbConnection connection,
            DbTransaction transaction,
            IReadOnlyList<OeeSnapshotRequest> requests,
            CancellationToken cancellationToken = default)
        {
            var snapshots = await _inner.CalculateRangesAsync(
                connection,
                transaction,
                requests,
                cancellationToken);
            MutateOnce();
            return snapshots;
        }

        private void MutateOnce()
        {
            if (Interlocked.Increment(ref _calls) != 1)
            {
                return;
            }

            _mutate();
            Mutated = true;
        }
    }

    private void CreateSchema()
    {
        using var connection = _factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE SensorData (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                TagId TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                Value REAL NOT NULL,
                Quality INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE alarm_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                rule_id TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                rule_name TEXT NOT NULL,
                severity TEXT NOT NULL,
                alarm_type TEXT NOT NULL,
                state TEXT NOT NULL,
                value_at_trigger REAL NOT NULL,
                threshold_value REAL NOT NULL,
                triggered_at TEXT NOT NULL,
                cleared_at TEXT NULL,
                acknowledged_at TEXT NULL,
                acknowledged_by TEXT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private void InsertSensor(
        string tagId,
        DateTimeOffset timestamp,
        double value,
        Quality quality)
    {
        using var connection = _factory.CreateConnection();
        InsertSensor(connection, tagId, timestamp, value, quality);
    }

    private static void InsertSensor(
        SqliteConnection connection,
        string tagId,
        DateTimeOffset timestamp,
        double value,
        Quality quality)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SensorData (TagId, Timestamp, Value, Quality, CreatedAt)
            VALUES (@TagId, @Timestamp, @Value, @Quality, @Timestamp);
            """;
        command.Parameters.AddWithValue("@TagId", tagId);
        command.Parameters.AddWithValue("@Timestamp", timestamp.ToString("O"));
        command.Parameters.AddWithValue("@Value", value);
        command.Parameters.AddWithValue("@Quality", (int)quality);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
