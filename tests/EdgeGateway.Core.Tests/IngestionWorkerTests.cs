using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Alarm;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Scada;
using EdgeGateway.Host.Workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// Unit tests for <see cref="IngestionWorker"/> — validates channel
/// bounded capacity and batching queue execution behaviour.
/// </summary>
public sealed class IngestionWorkerTests
{
    private static IngestionWorker CreateWorker(
        int channelCapacity = 100)
    {
        var filter = Substitute.For<ITagFilter>();
        var writer = Substitute.For<ISqliteBatchWriter>();
        var alarm = Substitute.For<IAlarmEngine>();
        var scadaAlarms = Substitute.For<AlarmEvaluatorService>();
        var calculated = Substitute.For<CalculatedTagEvaluator>();
        var broadcaster = Substitute.For<TelemetryBroadcaster>();
        var logger = Substitute.For<ILogger<IngestionWorker>>();

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ChannelCapacity"] = channelCapacity.ToString()
            })
            .Build();

        return new IngestionWorker(filter, writer, alarm, scadaAlarms, calculated, broadcaster, config, logger);
    }

    [Fact]
    public async Task Writer_WhenChannelCapacityExceeded_TryWriteReturnsFalse()
    {
        // Arrange
        var worker = CreateWorker(channelCapacity: 10);

        // Act: Write up to capacity
        for (int i = 0; i < 10; i++)
        {
            await worker.Writer.WriteAsync(new TagValue($"tag{i}", DateTimeOffset.UtcNow, i));
        }

        var overflowResult = worker.Writer.TryWrite(new TagValue("overflow", DateTimeOffset.UtcNow, 999));
        Assert.False(overflowResult, "TryWrite should fail when channel is at capacity");

        worker.Writer.Complete();
    }

    [Fact]
    public async Task Writer_Complete_NoMoreWritesAccepted()
    {
        var worker = CreateWorker(channelCapacity: 10);

        worker.Writer.Complete();

        await Assert.ThrowsAsync<ChannelClosedException>(async () =>
        {
            await worker.Writer.WriteAsync(new TagValue("after-complete", DateTimeOffset.UtcNow, 1.0));
        });
    }

    [Fact]
    public void Writer_DefaultCapacity_IsConfigured()
    {
        var worker = CreateWorker(channelCapacity: 50);

        Assert.Equal(50, worker.Capacity);
    }

    [Fact]
    public void Writer_PendingCount_ReflectsUnconsumedItems()
    {
        var worker = CreateWorker(channelCapacity: 50);

        // No reader consuming — pending count should increase
        Assert.True(worker.Writer.TryWrite(new TagValue("t1", DateTimeOffset.UtcNow, 1.0)));
        Assert.Equal(1, worker.PendingCount);
    }

    [Fact]
    public void Constructor_DefaultCapacity_WhenConfigMissingOrZero()
    {
        var filter = Substitute.For<ITagFilter>();
        var writer = Substitute.For<ISqliteBatchWriter>();
        var alarm = Substitute.For<IAlarmEngine>();
        var scadaAlarms = Substitute.For<AlarmEvaluatorService>();
        var calculated = Substitute.For<CalculatedTagEvaluator>();
        var broadcaster = Substitute.For<TelemetryBroadcaster>();
        var logger = Substitute.For<ILogger<IngestionWorker>>();

        // No ChannelCapacity key at all → falls back to 5000
        var config = new ConfigurationBuilder().Build();

        var worker = new IngestionWorker(filter, writer, alarm, scadaAlarms, calculated, broadcaster, config, logger);

        Assert.Equal(5000, worker.Capacity);
    }
}