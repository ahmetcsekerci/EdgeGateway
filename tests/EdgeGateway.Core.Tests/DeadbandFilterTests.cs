using EdgeGateway.Core.Filters;
using EdgeGateway.Core.Models;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// Unit tests for <see cref="DeadbandFilter"/> — validates
/// deadband threshold pass/suppress behaviour.
/// </summary>
public sealed class DeadbandFilterTests
{
    [Fact]
    public void ShouldProcess_WithNullPrevious_ReturnsTrue()
    {
        var filter = new DeadbandFilter(0.5);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 100.0);
        TagValue? previous = null;

        var result = filter.ShouldProcess(in current, in previous);

        Assert.True(result);
    }

    [Fact]
    public void ShouldProcess_ChangeBelowDeadband_ReturnsFalse()
    {
        var filter = new DeadbandFilter(0.5);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 100.3);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.False(result);
    }

    [Fact]
    public void ShouldProcess_ChangeAboveDeadband_ReturnsTrue()
    {
        var filter = new DeadbandFilter(0.5);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 100.6);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.True(result);
    }

    [Fact]
    public void ShouldProcess_ChangeExactlyAtDeadband_ReturnsFalse()
    {
        var filter = new DeadbandFilter(0.5);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 100.5);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.False(result);
    }

    [Fact]
    public void ShouldProcess_ZeroDeadband_AlwaysReturnsTrue()
    {
        var filter = new DeadbandFilter(0.0);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 100.000001);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.True(result);
    }

    [Fact]
    public void ShouldProcess_LargeDeadband_SuppressesSmallChanges()
    {
        var filter = new DeadbandFilter(10.0);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 109.9);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.False(result);
    }

    [Fact]
    public void ShouldProcess_LargeDeadband_PassesLargeChanges()
    {
        var filter = new DeadbandFilter(10.0);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 110.1);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.True(result);
    }

    [Fact]
    public void Constructor_NegativeDeadband_ThrowsArgumentOutOfRangeException()
    {
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new DeadbandFilter(-0.1));
        Assert.Contains("negatif", ex.Message);
    }

    [Fact]
    public void Deadband_PropertyIsSettable()
    {
        var filter = new DeadbandFilter(0.5);
        filter.Deadband = 2.0;

        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 101.9);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.False(result);
    }

    [Fact]
    public void ShouldProcess_ZeroValueChangeWithZeroPrevious_ReturnsTrue()
    {
        var filter = new DeadbandFilter(0.5);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 0.0);
        TagValue? previous = null;

        var result = filter.ShouldProcess(in current, in previous);

        Assert.True(result);
    }

    [Fact]
    public void ShouldProcess_NegativeGoingChangeAboveDeadband_ReturnsTrue()
    {
        var filter = new DeadbandFilter(0.5);
        var previous = new TagValue("tag1", DateTimeOffset.UtcNow.AddSeconds(-1), 100.0);
        var current = new TagValue("tag1", DateTimeOffset.UtcNow, 99.4);
        TagValue? prev = previous;

        var result = filter.ShouldProcess(in current, in prev);

        Assert.True(result);
    }
}