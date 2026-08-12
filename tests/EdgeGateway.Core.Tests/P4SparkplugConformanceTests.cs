using System.Text;
using EdgeGateway.Host.Adapters;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class P4SparkplugConformanceTests
{
    [Fact]
    public void Topic_UsesSparkplugNamespaceAndMessageType()
    {
        Assert.Equal("spBv1.0/plant-a/NDATA/edge-01",
            SparkplugBEncoder.BuildTopic("plant-a", SparkplugBEncoder.MessageType.NDATA, "edge-01"));
        Assert.Equal("spBv1.0/plant-a/DDATA/edge-01/press-1",
            SparkplugBEncoder.BuildTopic("plant-a", SparkplugBEncoder.MessageType.DDATA, "edge-01", "press-1"));
    }

    [Fact]
    public void DataPayload_IsBinaryProtobuf_NotLegacyJson()
    {
        var payload = SparkplugBEncoder.EncodeDataPayload("edge-01", null, 7,
        [
            new MetricValue
            {
                MetricName = "motor/speed",
                Value = 42.5,
                Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000),
                DataType = "Double"
            }
        ]);

        Assert.NotEmpty(payload);
        Assert.Equal(0x08, payload[0]); // Payload.timestamp field #1, varint wire type.
        Assert.DoesNotContain((byte)'{', payload.Take(Math.Min(payload.Length, 8)));
        Assert.DoesNotContain("metrics", Encoding.UTF8.GetString(payload), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DataPayload_RoundTripsDoubleMetric()
    {
        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_123);
        var payload = SparkplugBEncoder.EncodeDataPayload("edge-01", null, 9,
        [new MetricValue { MetricName = "temperature", Value = 23.75, Timestamp = timestamp }]);

        var decoded = Assert.Single(SparkplugBEncoder.DecodePayload(payload));
        Assert.Equal("temperature", decoded.MetricName);
        Assert.Equal(23.75, decoded.Value, 8);
        Assert.Equal(timestamp, decoded.Timestamp);
        Assert.Equal("Double", decoded.DataType);
    }

    [Fact]
    public void BirthPayload_ContainsMetricDefinitionButNoSyntheticValue()
    {
        var payload = SparkplugBEncoder.EncodeBirthPayload("edge-01", null, 1,
        [new MetricDefinition { MetricName = "pump/rpm", DataType = "Double", Unit = "rpm" }]);

        Assert.NotEmpty(payload);
        // Definition-only birth metric is intentionally ignored by the scalar data decoder
        // because it contains no metric value field.
        Assert.Empty(SparkplugBEncoder.DecodePayload(payload));
    }

    [Fact]
    public void TruncatedPayload_FailsClosed()
    {
        Assert.Throws<FormatException>(() => SparkplugBEncoder.DecodePayload([0x12, 0x08, 0x0A]));
    }
}
