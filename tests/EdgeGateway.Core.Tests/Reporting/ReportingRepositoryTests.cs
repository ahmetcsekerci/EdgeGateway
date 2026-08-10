using EdgeGateway.Host.Reporting;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests.Reporting;

public sealed class ReportingRepositoryTests : IAsyncLifetime
{
    private readonly string _directory;
    private readonly ReportingRepository _repository;

    public ReportingRepositoryTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "edgegateway-reporting-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={Path.Combine(_directory, "reporting.db")}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
        _repository = new ReportingRepository(factory, NullLogger<ReportingRepository>.Instance);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task InitializeAndScheduleCrud_AreIdempotent()
    {
        await _repository.InitializeAsync();
        await _repository.InitializeAsync();
        var definition = Definition(DateTimeOffset.UtcNow.AddHours(1));

        var created = await _repository.CreateScheduleAsync(definition);
        var listed = await _repository.ListSchedulesAsync();
        Assert.Single(listed);
        Assert.Equal(created.Id, listed[0].Id);

        definition.Name = "Updated schedule";
        definition.Enabled = false;
        definition.NextRunAtUtc = null;
        var updated = await _repository.UpdateScheduleAsync(created.Id, definition);
        Assert.NotNull(updated);
        Assert.Equal("Updated schedule", updated.Name);
        Assert.False(updated.Enabled);
        Assert.Null(updated.NextRunAtUtc);

        Assert.True(await _repository.DeleteScheduleAsync(created.Id));
        Assert.Empty(await _repository.ListSchedulesAsync());
    }

    [Fact]
    public async Task AtomicClaim_AllowsOnlyOneOwnerAndTracksNextRun()
    {
        var now = DateTimeOffset.UtcNow;
        var created = await _repository.CreateScheduleAsync(Definition(now.AddMinutes(-5)));

        var first = await _repository.TryClaimDueScheduleAsync(now, TimeSpan.FromMinutes(5));
        var second = await _repository.TryClaimDueScheduleAsync(now, TimeSpan.FromMinutes(5));

        Assert.NotNull(first);
        Assert.Equal(created.Id, first.Id);
        Assert.False(string.IsNullOrWhiteSpace(first.ClaimToken));
        Assert.Null(second);

        var completed = now.AddMinutes(1);
        var next = now.AddHours(1);
        await _repository.CompleteClaimAsync(first.Id, first.ClaimToken!, completed, next);
        var stored = await _repository.GetScheduleAsync(created.Id);
        Assert.NotNull(stored);
        Assert.Equal(completed, stored.LastRunAtUtc);
        Assert.Equal(next, stored.NextRunAtUtc);
        Assert.Null(stored.ClaimToken);
    }

    [Fact]
    public async Task GenerationLog_PersistsArtifactsDurationAndEmailResult()
    {
        var started = DateTimeOffset.UtcNow;
        var log = await _repository.BeginLogAsync(new ReportGenerationCommand
        {
            ReportType = ReportTypes.OeeDowntime,
            Formats = new List<string> { ReportFormats.Pdf, ReportFormats.Excel },
            WindowHours = 8,
            Recipients = new List<string> { "ops@example.com" },
        }, started);

        await _repository.CompleteLogAsync(
            log.Id,
            ReportRunStatuses.Success,
            started.AddSeconds(2),
            2_000,
            "/reports/a.pdf",
            "/reports/a.xlsx",
            emailSuccess: true,
            emailMessage: "sent",
            errorMessage: null);

        var stored = await _repository.GetLogAsync(log.Id);
        Assert.NotNull(stored);
        Assert.Equal(ReportRunStatuses.Success, stored.Status);
        Assert.Equal(2_000, stored.DurationMs);
        Assert.True(stored.EmailSuccess);
        Assert.Equal(new List<string> { ReportFormats.Pdf, ReportFormats.Excel }, stored.ToDto().AvailableFormats);
    }

    private static ReportDefinition Definition(DateTimeOffset nextRun) => new()
    {
        Name = "Test schedule",
        ReportType = ReportTypes.DailyProductionSummary,
        Formats = new List<string> { ReportFormats.Pdf },
        WindowHours = 24,
        Recipients = new List<string>(),
        CronExpression = "0 6 * * *",
        TimeZoneId = "UTC",
        Enabled = true,
        NextRunAtUtc = nextRun,
    };
}
