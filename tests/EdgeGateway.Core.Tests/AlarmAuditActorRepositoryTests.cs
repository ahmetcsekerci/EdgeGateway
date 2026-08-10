using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class AlarmAuditActorRepositoryTests : IDisposable
{
    private readonly string _databasePath;
    private readonly SqliteScadaAlarmRepository _repository;

    public AlarmAuditActorRepositoryTests()
    {
        _databasePath = Path.Combine(
            Path.GetTempPath(),
            $"alarm-actor-test-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={_databasePath}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);

        new SqliteMigrator(factory).MigrateAsync().GetAwaiter().GetResult();
        _repository = new SqliteScadaAlarmRepository(factory);
    }

    [Fact]
    public async Task Shelving_PersistsVerifiedActorProvidedByEndpointLayer()
    {
        var now = DateTimeOffset.UtcNow;
        var eventId = await _repository.InsertEventAsync(new ScadaAlarmEvent
        {
            RuleId = "rule-1",
            TagId = "tag-1",
            RuleName = "High pressure",
            State = AlarmStates.ActiveUnack,
            ValueAtTrigger = 12,
            ThresholdValue = 10,
            TriggeredAt = now,
            LastOccurrenceTime = now,
        });

        Assert.True(await _repository.ShelveAsync(
            eventId,
            now.AddMinutes(30),
            "verified-operator",
            "maintenance"));

        var stored = await _repository.GetEventByIdAsync(eventId);
        Assert.NotNull(stored);
        Assert.Equal("verified-operator", stored.ShelvedBy);
    }

    [Fact]
    public async Task Suppression_PersistsVerifiedActorProvidedByEndpointLayer()
    {
        var rule = await _repository.SaveRuleAsync(new ScadaAlarmRule
        {
            TagId = "tag-2",
            Name = "Low flow",
        });

        Assert.True(await _repository.SuppressRuleAsync(
            rule.Id,
            DateTimeOffset.UtcNow.AddHours(1),
            "verified-supervisor",
            "planned work"));

        var stored = await _repository.GetRuleByIdAsync(rule.Id);
        Assert.NotNull(stored);
        Assert.Equal("verified-supervisor", stored.SuppressedBy);

        // Generic rule CRUD must neither spoof nor erase server-controlled
        // suppression audit state.
        stored.Name = "Low flow updated";
        stored.SuppressedBy = "body-spoof";
        var updated = await _repository.SaveRuleAsync(stored);
        Assert.Equal("verified-supervisor", updated.SuppressedBy);
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _databasePath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
