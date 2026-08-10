using EdgeGateway.Core.Models;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class OeeEngineTests
{
    [Fact]
    public void Calculate_UsesAvailabilityTimesPerformanceTimesQuality()
    {
        var start = DateTimeOffset.UtcNow.AddHours(-8);
        var snapshot = OeeCalculator.Calculate(new OeeCalculationInput(
            start,
            start.AddHours(8),
            PlannedProductionMinutes: 480,
            ActualRunMinutes: 432,
            TotalPartsProduced: 1000,
            GoodPartsProduced: 980,
            IdealCycleTimeSeconds: 24.624));

        Assert.Equal(90, snapshot.AvailabilityPercent, 2);
        Assert.Equal(95, snapshot.PerformancePercent, 2);
        Assert.Equal(98, snapshot.QualityPercent, 2);
        Assert.Equal(83.79, snapshot.OeePercent, 2);
    }

    [Fact]
    public async Task CalculateRange_IgnoresBadQualityAndSmallCounterJitter()
    {
        using var database = new TemporaryOeeDatabase();
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        var end = start.AddHours(1);
        database.InsertSensor("machine_state", start.ToOffset(TimeSpan.FromHours(2)), 1, Quality.Good);
        database.InsertSensor("machine_state", end, 1, Quality.Good);
        database.InsertSensor("total_parts", start, 1000, Quality.Good);
        database.InsertSensor("total_parts", start.AddMinutes(10), 999, Quality.Good);
        database.InsertSensor("total_parts", start.AddMinutes(30), 5000, Quality.Bad);
        database.InsertSensor("total_parts", end, 1001, Quality.Good);

        var snapshot = await database.CreateEngine().CalculateRangeAsync(start, end);

        Assert.Equal(1, snapshot.TotalPartsProduced);
        Assert.Equal(100, snapshot.AvailabilityPercent, 2);
        Assert.Equal(100, snapshot.QualityPercent, 2);
        Assert.DoesNotContain(snapshot.DataWarnings, warning => warning.Contains("fewer than two", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CalculateRange_AttributesOverlappingAlarmsOnlyOnceDuringDowntime()
    {
        using var database = new TemporaryOeeDatabase();
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        var end = start.AddHours(1);
        database.InsertSensor("machine_state", start, 0, Quality.Good);
        database.InsertSensor("machine_state", end, 0, Quality.Good);
        database.InsertAlarm("Critical stop", "Critical", start, start.AddMinutes(30));
        database.InsertAlarm("Warning stop", "Warning", start.AddMinutes(10), start.AddMinutes(40));

        var snapshot = await database.CreateEngine().CalculateRangeAsync(start, end);

        Assert.Equal(60, snapshot.DowntimeMinutes, 2);
        Assert.Equal(30, snapshot.DowntimeBreakdown["Critical stop"], 2);
        Assert.Equal(10, snapshot.DowntimeBreakdown["Warning stop"], 2);
        Assert.Equal(20, snapshot.DowntimeBreakdown["Unclassified downtime"], 2);
        Assert.Equal(snapshot.DowntimeMinutes, snapshot.DowntimeBreakdown.Values.Sum(), 2);
    }

    [Fact]
    public async Task CalculateRange_ExcludesStaleTelemetryFromAvailabilityAndDowntime()
    {
        using var database = new TemporaryOeeDatabase(stateStaleAfterSeconds: 600);
        var start = DateTimeOffset.UtcNow.AddHours(-1);
        var end = start.AddHours(1);
        database.InsertSensor("machine_state", start, 1, Quality.Good);

        var snapshot = await database.CreateEngine().CalculateRangeAsync(start, end);

        Assert.Equal(60, snapshot.PlannedProductionMinutes, 2);
        Assert.Equal(10, snapshot.EvaluatedProductionMinutes, 2);
        Assert.Equal(50, snapshot.UnknownStateMinutes, 2);
        Assert.Equal(16.67, snapshot.DataCoveragePercent, 2);
        Assert.Equal(100, snapshot.AvailabilityPercent, 2);
        Assert.Equal(0, snapshot.DowntimeMinutes, 2);
        Assert.Empty(snapshot.DowntimeBreakdown);
        Assert.Contains(snapshot.DataWarnings, warning => warning.Contains("excluded", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("2026-01-05T05:00:00Z")]
    [InlineData("2026-07-06T04:00:00Z")]
    public void ProductionCalendar_ConvertsLocalShiftBoundaryUsingSiteTimeZone(
        string expectedStartUtc)
    {
        var expected = DateTimeOffset.Parse(expectedStartUtc);
        var calendar = new OeeProductionCalendar(new OeeOptions
        {
            SiteTimeZone = "Europe/Berlin",
            Shifts =
            [
                new OeeShiftDefinition
                {
                    Name = "Day",
                    StartLocalTime = "06:00",
                    DurationMinutes = 480,
                    DaysOfWeek = ["Monday"],
                },
            ],
        });

        var occurrences = calendar.GetShiftOccurrences(
            expected.AddHours(-1),
            expected.AddHours(9));

        var shift = Assert.Single(occurrences);
        Assert.Equal(expected, shift.StartUtc);
        Assert.Equal(expected.AddHours(8), shift.EndUtc);
    }

    [Fact]
    public void ProductionCalendar_UsesStartDayForShiftCrossingMidnight()
    {
        var calendar = new OeeProductionCalendar(new OeeOptions
        {
            SiteTimeZone = "UTC",
            Shifts =
            [
                new OeeShiftDefinition
                {
                    Name = "Night",
                    StartLocalTime = "22:00",
                    DurationMinutes = 480,
                    DaysOfWeek = ["Monday"],
                },
            ],
        });
        var start = DateTimeOffset.Parse("2026-01-05T21:00:00Z");

        var shift = Assert.Single(calendar.GetShiftOccurrences(start, start.AddHours(10)));

        Assert.Equal("Night", shift.Name);
        Assert.Equal(new DateOnly(2026, 1, 5), shift.LocalScheduleDate);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T22:00:00Z"), shift.StartUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-06T06:00:00Z"), shift.EndUtc);
    }

    [Fact]
    public void ProductionCalendar_AppliesExplicitProductionWindowsAndPlannedBreaks()
    {
        var calendar = new OeeProductionCalendar(new OeeOptions
        {
            SiteTimeZone = "UTC",
            Shifts =
            [
                new OeeShiftDefinition
                {
                    Name = "Day",
                    StartLocalTime = "06:00",
                    DurationMinutes = 480,
                    DaysOfWeek = ["Monday"],
                    PlannedProductionIntervals =
                    [
                        new OeeScheduleInterval { StartOffsetMinutes = 0, DurationMinutes = 180 },
                        new OeeScheduleInterval { StartOffsetMinutes = 240, DurationMinutes = 240 },
                    ],
                    PlannedBreaks =
                    [
                        new OeeScheduleInterval { StartOffsetMinutes = 60, DurationMinutes = 15 },
                    ],
                },
            ],
        });
        var start = DateTimeOffset.Parse("2026-01-05T05:00:00Z");

        var intervals = calendar.GetPlannedProductionIntervals(start, start.AddHours(10));

        Assert.Equal(3, intervals.Count);
        Assert.Equal(405, intervals.Sum(interval => interval.Duration.TotalMinutes), 2);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T06:00:00Z"), intervals[0].StartUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T07:00:00Z"), intervals[0].EndUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T07:15:00Z"), intervals[1].StartUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T09:00:00Z"), intervals[1].EndUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T10:00:00Z"), intervals[2].StartUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-01-05T14:00:00Z"), intervals[2].EndUtc);
    }

    [Fact]
    public async Task CalculateRange_ExcludesPlannedBreakFromTimeCountersAndOee()
    {
        using var database = new TemporaryOeeDatabase();
        var start = DateTimeOffset.Parse("2026-01-05T06:00:00Z");
        var end = start.AddHours(1);
        database.InsertSensor("machine_state", start, 1, Quality.Good);
        database.InsertSensor("machine_state", start.AddMinutes(20), 0, Quality.Good);
        database.InsertSensor("machine_state", start.AddMinutes(30), 1, Quality.Good);
        database.InsertSensor("machine_state", end, 1, Quality.Good);
        database.InsertSensor("total_parts", start, 100, Quality.Good);
        database.InsertSensor("total_parts", start.AddMinutes(20), 120, Quality.Good);
        database.InsertSensor("total_parts", start.AddMinutes(30), 120, Quality.Good);
        database.InsertSensor("total_parts", end, 150, Quality.Good);
        database.InsertSensor("good_parts", start, 100, Quality.Good);
        database.InsertSensor("good_parts", start.AddMinutes(20), 120, Quality.Good);
        database.InsertSensor("good_parts", start.AddMinutes(30), 120, Quality.Good);
        database.InsertSensor("good_parts", end, 150, Quality.Good);
        database.InsertSensor("ideal_cycle_time_sec", start, 60, Quality.Good);

        var snapshot = await database.CreateEngine(options =>
        {
            options.SiteTimeZone = "UTC";
            options.Shifts =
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
        }).CalculateRangeAsync(start, end);

        Assert.Equal(50, snapshot.PlannedProductionMinutes, 2);
        Assert.Equal(50, snapshot.EvaluatedProductionMinutes, 2);
        Assert.Equal(0, snapshot.UnknownStateMinutes, 2);
        Assert.Equal(100, snapshot.DataCoveragePercent, 2);
        Assert.Equal(50, snapshot.ActualRunMinutes, 2);
        Assert.Equal(0, snapshot.DowntimeMinutes, 2);
        Assert.Equal(50, snapshot.TotalPartsProduced);
        Assert.Equal(100, snapshot.AvailabilityPercent, 2);
        Assert.Equal(100, snapshot.PerformancePercent, 2);
        Assert.Equal(100, snapshot.QualityPercent, 2);
        Assert.Equal(100, snapshot.OeePercent, 2);
    }

    [Fact]
    public async Task CalculateRange_WeightsPerformanceAcrossIdealCycleRecipeChange()
    {
        using var database = new TemporaryOeeDatabase();
        var start = DateTimeOffset.Parse("2026-01-05T06:00:00Z");
        var end = start.AddHours(1);
        database.InsertSensor("machine_state", start, 1, Quality.Good);
        database.InsertSensor("machine_state", end, 1, Quality.Good);
        database.InsertSensor("total_parts", start, 0, Quality.Good);
        database.InsertSensor("total_parts", end, 90, Quality.Good);
        database.InsertSensor("good_parts", start, 0, Quality.Good);
        database.InsertSensor("good_parts", end, 90, Quality.Good);
        database.InsertSensor("ideal_cycle_time_sec", start, 60, Quality.Good);
        database.InsertSensor("ideal_cycle_time_sec", start.AddMinutes(30), 30, Quality.Good);

        var snapshot = await database.CreateEngine().CalculateRangeAsync(start, end);

        Assert.Equal(90, snapshot.TotalPartsProduced);
        Assert.Equal(40, snapshot.IdealCycleTimeSeconds, 2);
        Assert.Equal(100, snapshot.PerformancePercent, 2);
        Assert.Equal(100, snapshot.OeePercent, 2);
    }

    private sealed class TemporaryOeeDatabase : IDisposable
    {
        private readonly string _directory;
        private readonly SqliteConnectionFactory _factory;

        private readonly int _stateStaleAfterSeconds;

        public TemporaryOeeDatabase(int stateStaleAfterSeconds = 7200)
        {
            _stateStaleAfterSeconds = stateStaleAfterSeconds;
            _directory = Path.Combine(Path.GetTempPath(), "edgegateway-oee", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            _factory = new SqliteConnectionFactory(
                Options.Create(new SqliteOptions
                {
                    ConnectionString = $"Data Source={Path.Combine(_directory, "oee.db")}",
                }),
                NullLogger<SqliteConnectionFactory>.Instance);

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
                    rule_name TEXT NOT NULL,
                    severity TEXT NOT NULL,
                    triggered_at TEXT NOT NULL,
                    cleared_at TEXT NULL
                );
                """;
            command.ExecuteNonQuery();
        }

        public OeeEngine CreateEngine(Action<OeeOptions>? configure = null)
        {
            var options = new OeeOptions
            {
                StateStaleAfterSeconds = _stateStaleAfterSeconds,
                DefaultIdealCycleTimeSeconds = 60,
                CounterResetMinimumDrop = 10,
                CounterResetDropRatio = 0.5,
                CounterResetNearZero = 5,
            };
            configure?.Invoke(options);
            return new OeeEngine(_factory, Options.Create(options));
        }

        public void InsertSensor(string tagId, DateTimeOffset timestamp, double value, Quality quality)
        {
            using var connection = _factory.CreateConnection();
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

        public void InsertAlarm(
            string reason,
            string severity,
            DateTimeOffset triggered,
            DateTimeOffset cleared)
        {
            using var connection = _factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO alarm_events (rule_name, severity, triggered_at, cleared_at)
                VALUES (@Reason, @Severity, @Triggered, @Cleared);
                """;
            command.Parameters.AddWithValue("@Reason", reason);
            command.Parameters.AddWithValue("@Severity", severity);
            command.Parameters.AddWithValue("@Triggered", triggered.ToString("O"));
            command.Parameters.AddWithValue("@Cleared", cleared.ToString("O"));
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
}
