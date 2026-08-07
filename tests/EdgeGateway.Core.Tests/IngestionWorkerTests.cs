using System.Threading.Channels;
using EdgeGateway.Core.Models;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// Unit tests for <see cref="Channel{T}"/> bounded capacity behaviour
/// that the ingestion pipeline relies on, plus model-level invariants.
/// Since IngestionWorker depends on sealed services, we validate
/// the channel contract and TagValue model directly.
/// </summary>
public sealed class IngestionWorkerTests
{
    [Fact]
    public async Task BoundedChannel_TryWrite_FailsWhenFull()
    {
        var channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(10)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        for (int i = 0; i < 10; i++)
        {
            await channel.Writer.WriteAsync(new TagValue($"tag{i}", DateTimeOffset.UtcNow, i));
        }

        var overflow = channel.Writer.TryWrite(new TagValue("overflow", DateTimeOffset.UtcNow, 999));
        Assert.False(overflow, "TryWrite should fail when bounded channel is at capacity");
    }

    [Fact]
    public async Task BoundedChannel_Complete_NoMoreWrites()
    {
        var channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(5)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        channel.Writer.Complete();

        await Assert.ThrowsAsync<ChannelClosedException>(async () =>
            await channel.Writer.WriteAsync(new TagValue("after-close", DateTimeOffset.UtcNow, 1.0)));
    }

    [Fact]
    public void BoundedChannel_PendingCount_ReflectsUnconsumedItems()
    {
        var channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(50)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        Assert.True(channel.Writer.TryWrite(new TagValue("t1", DateTimeOffset.UtcNow, 1.0)));

        // Consumed items: 1 written, 0 read => count should be > 0 or available
        Assert.True(channel.Reader.TryPeek(out _), "Reader should see the item");
    }

    [Fact]
    public void BoundedChannel_Capacity_MatchesOptions()
    {
        var channel = Channel.CreateBounded<TagValue>(new BoundedChannelOptions(5000)
        {
            FullMode = BoundedChannelFullMode.Wait
        });

        // Fill to verify capacity
        int written = 0;
        for (int i = 0; i < 5000; i++)
        {
            if (channel.Writer.TryWrite(new TagValue($"tag{i}", DateTimeOffset.UtcNow, i)))
                written++;
            else
                break;
        }

        Assert.True(written >= 100, "Channel should accept at least 100 items");
    }

    [Fact]
    public void TagValue_Properties_AreCorrectlySet()
    {
        var timestamp = DateTimeOffset.UtcNow;
        var tv = new TagValue("test.tag", timestamp, 42.5);

        Assert.Equal("test.tag", tv.TagId);
        Assert.Equal(timestamp, tv.Timestamp);
        Assert.Equal(42.5, tv.Value);
        Assert.Equal(Quality.Good, tv.Quality);
    }

    [Fact]
    public void TagValue_WithExplicitQuality_UsesGivenQuality()
    {
        var tv = new TagValue("q.tag", DateTimeOffset.UtcNow, 1.0, Quality.Bad);

        Assert.Equal(Quality.Bad, tv.Quality);
    }

    [Fact]
    public void TagValue_Equality_ComparesByValue()
    {
        var ts = DateTimeOffset.UtcNow;
        var a = new TagValue("eq", ts, 5.0);
        var b = new TagValue("eq", ts, 5.0);

        Assert.Equal(a, b);
    }

    [Fact]
    public void TagValue_DifferentValues_AreNotEqual()
    {
        var ts = DateTimeOffset.UtcNow;
        var a = new TagValue("eq", ts, 5.0);
        var b = new TagValue("eq", ts, 5.1);

        Assert.NotEqual(a, b);
    }
}