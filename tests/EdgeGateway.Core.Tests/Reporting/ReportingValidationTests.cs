using EdgeGateway.Host.Reporting;
using EdgeGateway.Host.Api;
using System.Text.Json;
using Xunit;

namespace EdgeGateway.Core.Tests.Reporting;

public sealed class ReportingValidationTests
{
    private readonly ReportRequestValidator _validator = new(new ReportingOptions());

    [Fact]
    public void ValidateSchedule_NormalizesValuesAndCalculatesNextUtcRun()
    {
        var now = new DateTimeOffset(2026, 8, 10, 12, 34, 0, TimeSpan.Zero);
        var result = _validator.ValidateSchedule(new ReportScheduleRequest
        {
            Name = " Daily production ",
            ReportType = "dailyproductionsummary",
            Formats = new List<string> { "pdf", "xlsx", "PDF" },
            WindowHours = 24,
            Recipients = new List<string> { "OPS@example.com", "ops@example.com" },
            CronExpression = "0 6 * * *",
            TimeZoneId = "UTC",
            Enabled = true,
        }, now);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Value);
        Assert.Equal("Daily production", result.Value.Name);
        Assert.Equal(ReportTypes.DailyProductionSummary, result.Value.ReportType);
        Assert.Equal(new List<string> { ReportFormats.Pdf, ReportFormats.Excel }, result.Value.Formats);
        Assert.Single(result.Value.Recipients);
        Assert.Equal(new DateTimeOffset(2026, 8, 11, 6, 0, 0, TimeSpan.Zero), result.Value.NextRunAtUtc);
    }

    [Fact]
    public void ValidateSchedule_RejectsInvalidCronTimeZoneFormatAndRecipient()
    {
        var result = _validator.ValidateSchedule(new ReportScheduleRequest
        {
            Name = "Bad schedule",
            ReportType = ReportTypes.ShiftPerformance,
            Formats = new List<string> { "Csv" },
            WindowHours = 24,
            Recipients = new List<string> { "not-an-email" },
            CronExpression = "not cron",
            TimeZoneId = "Mars/Olympus_Mons",
        }, DateTimeOffset.UtcNow);

        Assert.False(result.IsValid);
        Assert.Null(result.Value);
        Assert.Contains(result.Errors, x => x.Contains("format", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, x => x.Contains("email", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, x => x.Contains("cron", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateSchedule_AcceptsSixFieldCronWithSeconds()
    {
        var now = new DateTimeOffset(2026, 8, 10, 12, 34, 5, TimeSpan.Zero);
        var result = _validator.ValidateSchedule(new ReportScheduleRequest
        {
            Name = "Frequent report",
            ReportType = ReportTypes.ShiftPerformance,
            Formats = new List<string> { ReportFormats.Pdf },
            WindowHours = 1,
            CronExpression = "30 * * * * *",
            TimeZoneId = "UTC",
        }, now);

        Assert.True(result.IsValid);
        Assert.Equal(new DateTimeOffset(2026, 8, 10, 12, 34, 30, TimeSpan.Zero), result.Value!.NextRunAtUtc);
    }

    [Fact]
    public void ValidateGenerate_RejectsUnsupportedTypeAndUnsafeWindow()
    {
        var result = _validator.ValidateGenerate(new ReportGenerateRequest
        {
            ReportType = "UnknownReport",
            Formats = new List<string> { ReportFormats.Pdf },
            WindowHours = 10_000,
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, x => x.Contains("report type", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, x => x.Contains("windowHours", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SourceGeneratedReportingDto_UsesExpectedApiPropertyNames()
    {
        var webContext = new EdgeJsonContext(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var json = JsonSerializer.Serialize(new ReportLogDto { Id = "abc" }, webContext.ReportLogDto);
        var hostOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        hostOptions.TypeInfoResolverChain.Insert(0, EdgeJsonContext.Default);
        var hostJson = JsonSerializer.Serialize(new ReportLogDto { Id = "abc" }, hostOptions);

        Assert.Contains("\"id\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Id\"", json, StringComparison.Ordinal);
        Assert.Contains("\"id\"", hostJson, StringComparison.Ordinal);
    }
}
