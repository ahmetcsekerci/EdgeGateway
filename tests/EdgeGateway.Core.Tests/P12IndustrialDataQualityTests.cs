using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P12IndustrialDataQualityTests
{
    [Fact]
    public void Legacy_tag_value_constructor_preserves_compatibility()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var sample = new TagValue("Line1.Speed", timestamp, 42.5);

        Assert.Equal(timestamp, sample.Timestamp);
        Assert.Equal(timestamp, sample.SourceTimestamp);
        Assert.Equal(timestamp, sample.GatewayTimestamp);
        Assert.Equal(Quality.Good, sample.Quality);
        Assert.Equal(QualityReason.None, sample.QualityReason);
        Assert.Equal(TimeSpan.Zero, sample.TransportDelay);
    }

    [Fact]
    public void Enriched_sample_preserves_provenance_and_reason()
    {
        var source = DateTimeOffset.UtcNow.AddMilliseconds(-250);
        var gateway = source.AddMilliseconds(250);
        var sample = new TagValue("PLC1.Temp", source, gateway, 88.2,
            Quality.Bad, QualityReason.CommunicationFailure, 123, "PLC-Line-1");

        Assert.Equal(TimeSpan.FromMilliseconds(250), sample.TransportDelay);
        Assert.Equal(123, sample.Sequence);
        Assert.Equal("PLC-Line-1", sample.Source);
        Assert.Equal(QualityReason.CommunicationFailure, sample.QualityReason);
    }

    [Fact]
    public void Non_good_sample_without_reason_is_normalized_to_unknown()
    {
        var sample = new TagValue("T1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            1, Quality.Bad, QualityReason.None);
        Assert.Equal(QualityReason.Unknown, sample.QualityReason);
    }

    [Fact]
    public void Diagnostics_marks_healthy_but_old_data_as_stale()
    {
        var adapter = new FakeAdapter
        {
            HealthValue = AdapterHealth.Healthy,
            LastRead = DateTime.UtcNow.AddMinutes(-1),
            Successes = 9,
            Failures = 1,
        };
        var entry = new RegisteredAdapter(adapter, adapter.Configuration);
        var record = new AdapterInstanceRecord
        {
            Id = "plc-1", Protocol = "ModbusTcp", Host = "127.0.0.1", Port = 502,
            PollingIntervalMs = 1000, Enabled = true,
        };

        var result = AdapterDiagnostics.Create(record, entry, DateTimeOffset.UtcNow);

        Assert.True(result.IsStale);
        Assert.Equal("Uncertain", result.Quality);
        Assert.Equal("Stale", result.QualityReason);
        Assert.Equal(90, result.SuccessRatePercent);
    }

    [Fact]
    public void Diagnostics_maps_degraded_connection_to_bad_communication_quality()
    {
        var adapter = new FakeAdapter { HealthValue = AdapterHealth.Degraded, Failures = 3 };
        var entry = new RegisteredAdapter(adapter, adapter.Configuration);
        var record = new AdapterInstanceRecord
        {
            Id = "plc-2", Protocol = "OpcUa", Host = "127.0.0.1", Port = 4840,
            PollingIntervalMs = 500, Enabled = true,
        };

        var result = AdapterDiagnostics.Create(record, entry, DateTimeOffset.UtcNow);

        Assert.Equal("Bad", result.Quality);
        Assert.Equal("CommunicationFailure", result.QualityReason);
    }

    private sealed class FakeAdapter : IProtocolAdapter
    {
        public AdapterHealth HealthValue { get; set; }
        public DateTime? LastRead { get; set; }
        public long Successes { get; set; }
        public long Failures { get; set; }
        public string InstanceName => "fake";
        public string AdapterType => "Fake";
        public AdapterHealth Health => HealthValue;
        public DateTime? LastSuccessfulRead => LastRead;
        public long SuccessfulReadCount => Successes;
        public long FailedReadCount => Failures;
        public AdapterConfiguration Configuration { get; } = new() { InstanceName = "fake", AdapterType = "Fake", Tags = [] };
        public Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public Task ReconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
