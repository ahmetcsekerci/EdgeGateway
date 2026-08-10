using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Kpi;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Scada;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EdgeGateway.Core.Tests.Reporting;

public sealed class ReportGenerationSmokeTests : IAsyncLifetime
{
    private readonly string _directory;
    private readonly SqliteConnectionFactory _factory;

    public ReportGenerationSmokeTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "edgegateway-report-generation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={Path.Combine(_directory, "generation.db")}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
    }

    public async Task InitializeAsync()
    {
        var now = DateTimeOffset.UtcNow;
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
            INSERT INTO SensorData (TagId, Timestamp, Value, Quality, CreatedAt) VALUES
                ('total_parts', @old, 100, 0, @old),
                ('total_parts', @now, 125, 0, @now),
                ('good_parts', @old, 95, 0, @old),
                ('good_parts', @now, 118, 0, @now),
                ('machine_state', @old, 1, 0, @old),
                ('machine_state', @now, 0, 0, @now);
            INSERT INTO alarm_events
                (rule_id, tag_id, rule_name, severity, alarm_type, state,
                 value_at_trigger, threshold_value, triggered_at, cleared_at)
            VALUES
                ('r1', 'machine_state', 'Machine stopped', 'Critical', 'DigitalMatch',
                 'ClearedAck', 0, 1, @old, @now);
            """;
        command.Parameters.AddWithValue("@old", now.AddHours(-1).ToString("O"));
        command.Parameters.AddWithValue("@now", now.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GenerateAsync_CreatesReadablePdfAndExcelArtifactsAndSuccessLog()
    {
        var options = new ReportingOptions
        {
            ReportsDirectory = Path.Combine(_directory, "reports"),
            QuestPdfLicense = "Community",
        };
        var oee = Substitute.For<IOeeSnapshotProvider>();
        var oeeSnapshot = new OeeSnapshot
        {
            OeePercent = 82.5,
            AvailabilityPercent = 90,
            PerformancePercent = 95,
            QualityPercent = 96.5,
            PlannedProductionMinutes = 60,
            ActualRunMinutes = 55,
            EvaluatedProductionMinutes = 58,
            UnknownStateMinutes = 2,
            DataCoveragePercent = 96.7,
            DowntimeMinutes = 5,
            TotalPartsProduced = 25,
            DefectiveParts = 2,
            WindowStartUtc = DateTime.UtcNow.AddHours(-8),
            WindowEndUtc = DateTime.UtcNow,
            CalculatedAtUtc = DateTime.UtcNow,
        };
        oee.CalculateRangeAsync(
                Arg.Any<System.Data.Common.DbConnection>(),
                Arg.Any<System.Data.Common.DbTransaction>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<bool>(),
                Arg.Any<CancellationToken>())
            .Returns(oeeSnapshot);
        oee.CalculateRangesAsync(
                Arg.Any<System.Data.Common.DbConnection>(),
                Arg.Any<System.Data.Common.DbTransaction>(),
                Arg.Any<IReadOnlyList<OeeSnapshotRequest>>(),
                Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<IReadOnlyList<OeeSnapshotRequest>>(2)
                .Select(_ => oeeSnapshot)
                .ToArray());

        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(_directory);
        var repository = new ReportingRepository(_factory, NullLogger<ReportingRepository>.Instance);
        var dataService = new ReportDataService(
            _factory,
            oee,
            options);
        var artifactStore = new ReportArtifactStore(options, environment);
        var renderer = new ReportArtifactRenderer(options);
        var smtp = new SmtpNotificationService(
            Substitute.For<ISmtpSettingsRepository>(),
            Substitute.For<IUserRepository>(),
            NullLogger<SmtpNotificationService>.Instance);
        var generator = new ReportGenerationService(
            repository,
            dataService,
            artifactStore,
            renderer,
            smtp,
            new AlwaysActiveReportExecutionGate(),
            options,
            NullLogger<ReportGenerationService>.Instance);

        var log = await generator.GenerateAsync(new ReportGenerationCommand
        {
            ReportType = ReportTypes.DailyProductionSummary,
            Formats = new List<string> { ReportFormats.Pdf, ReportFormats.Excel },
            WindowHours = 8,
        });

        Assert.Equal(ReportRunStatuses.Success, log.Status);
        Assert.NotNull(log.PdfPath);
        Assert.NotNull(log.ExcelPath);
        Assert.True(new FileInfo(log.PdfPath).Length > 500);
        Assert.True(new FileInfo(log.ExcelPath).Length > 500);
        Assert.True(artifactStore.TryResolveStoredPath(log.PdfPath, out _));

        using var workbook = new ClosedXML.Excel.XLWorkbook(log.ExcelPath);
        Assert.Contains("Summary", workbook.Worksheets.Select(x => x.Name));
        Assert.Equal("Daily Production Summary", workbook.Worksheet("Summary").Cell("A1").GetString());
        Assert.Equal("Data coverage", workbook.Worksheet("Summary").Cell("A11").GetString());
        Assert.Equal(96.7, workbook.Worksheet("Summary").Cell("B11").GetDouble(), 1);
        Assert.Equal("Unknown telemetry minutes", workbook.Worksheet("Summary").Cell("A14").GetString());
    }
}
