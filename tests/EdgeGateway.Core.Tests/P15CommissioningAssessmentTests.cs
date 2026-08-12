using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P15CommissioningAssessmentTests
{
    [Fact]
    public void Ready_requires_enabled_healthy_binding_and_fresh_good_telemetry()
    {
        var now = DateTimeOffset.Parse("2026-08-12T06:50:00Z");
        var record = Adapter("plc-1");
        var status = new AdapterInstanceStatus
        {
            Instance = record,
            Health = "Healthy",
            SubscribedTags = 1,
            SuccessfulReadCount = 10,
            LastSuccessfulRead = now.AddSeconds(-1).UtcDateTime,
        };
        var tags = new[] { new TagDefinition { TagId = "T1", AdapterInstance = "plc-1", Enabled = true } };
        var live = new[] { new TagValue("T1", now.AddSeconds(-1), now.AddSeconds(-1), 42, Quality.Good) };

        var report = CommissioningAssessment.Create(record, status, tags, live, now);

        Assert.True(report.Ready);
        Assert.Equal(100, report.ScorePercent);
        Assert.Equal(1, report.BoundTagCount);
        Assert.Equal(1, report.FreshTagCount);
        Assert.All(report.Checks, c => Assert.True(c.Passed));
    }

    [Fact]
    public void Stale_telemetry_prevents_commissioning_even_when_connection_is_healthy()
    {
        var now = DateTimeOffset.Parse("2026-08-12T06:50:00Z");
        var record = Adapter("plc-1");
        var status = new AdapterInstanceStatus { Instance = record, Health = "Healthy" };
        var tags = new[] { new TagDefinition { TagId = "T1", AdapterInstance = "plc-1", Enabled = true } };
        var stale = new[] { new TagValue("T1", now.AddMinutes(-2), now.AddMinutes(-2), 42, Quality.Good) };

        var report = CommissioningAssessment.Create(record, status, tags, stale, now);

        Assert.False(report.Ready);
        Assert.Contains(report.Checks, c => c.Id == "telemetry" && !c.Passed);
    }

    [Fact]
    public void Bad_quality_sample_does_not_count_as_commissioning_evidence()
    {
        var now = DateTimeOffset.Parse("2026-08-12T06:50:00Z");
        var record = Adapter("plc-1");
        var status = new AdapterInstanceStatus { Instance = record, Health = "Healthy" };
        var tags = new[] { new TagDefinition { TagId = "T1", AdapterInstance = "plc-1", Enabled = true } };
        var bad = new[]
        {
            new TagValue("T1", now, now, 42, Quality.Bad, QualityReason.CommunicationFailure),
        };

        var report = CommissioningAssessment.Create(record, status, tags, bad, now);

        Assert.False(report.Ready);
        Assert.Equal(0, report.FreshTagCount);
    }

    private static AdapterInstanceRecord Adapter(string id) => new()
    {
        Id = id,
        Name = id,
        Protocol = "ModbusTcp",
        Host = "127.0.0.1",
        Port = 502,
        PollingIntervalMs = 1000,
        Enabled = true,
    };
}
