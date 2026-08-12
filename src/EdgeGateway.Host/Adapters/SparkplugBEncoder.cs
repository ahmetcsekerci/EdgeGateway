using System.Buffers.Binary;
using System.Text;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Sparkplug B v3 payload codec using the official Eclipse Tahu protobuf wire layout.
/// The implementation deliberately supports the scalar metric subset used by the gateway
/// (Double plus metric definitions) without introducing reflection-based protobuf runtime code.
/// </summary>
public static class SparkplugBEncoder
{
    public const string Namespace = "spBv1.0";

    public enum MessageType : byte
    {
        NBIRTH = 0, NDEATH = 1, NDATA = 2, NCMD = 3,
        DBIRTH = 4, DDEATH = 5, DDATA = 6, DCMD = 7, STATE = 8
    }

    // Sparkplug specification DataType enumeration.
    private const uint DoubleDataType = 10;

    public static string BuildTopic(string groupId, MessageType messageType, string edgeNodeId, string? deviceId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentException.ThrowIfNullOrWhiteSpace(edgeNodeId);
        var topic = $"{Namespace}/{groupId}/{messageType}/{edgeNodeId}";
        return string.IsNullOrWhiteSpace(deviceId) ? topic : $"{topic}/{deviceId}";
    }

    public static byte[] EncodeMetricValue(string metricName, double value, DateTimeOffset timestamp) =>
        EncodePayload(timestamp, 0, [new MetricValue
        {
            MetricName = metricName,
            Value = value,
            Timestamp = timestamp,
            DataType = "Double"
        }]);

    public static byte[] EncodeDataPayload(string edgeNodeId, string? deviceId, long sequenceNumber,
        IReadOnlyList<MetricValue> metrics)
    {
        _ = edgeNodeId;
        _ = deviceId;
        return EncodePayload(DateTimeOffset.UtcNow, sequenceNumber, metrics);
    }

    public static byte[] EncodeBirthPayload(string edgeNodeId, string? deviceId, long sequenceNumber,
        IReadOnlyList<MetricDefinition> metricDefinitions)
    {
        _ = edgeNodeId;
        _ = deviceId;
        using var payload = new MemoryStream();
        WriteVarintField(payload, 1, (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        foreach (var definition in metricDefinitions)
        {
            using var metric = new MemoryStream();
            WriteStringField(metric, 1, definition.MetricName);
            WriteVarintField(metric, 4, MapDataType(definition.DataType));
            WriteBytesField(payload, 2, metric.ToArray());
        }
        WriteVarintField(payload, 3, unchecked((ulong)sequenceNumber));
        return payload.ToArray();
    }

    public static IReadOnlyList<MetricValue> DecodePayload(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var result = new List<MetricValue>();
        var offset = 0;
        while (offset < payload.Length)
        {
            var key = ReadVarint(payload, ref offset);
            var field = (int)(key >> 3);
            var wire = (int)(key & 7);
            if (field == 2 && wire == 2)
            {
                var metricBytes = ReadLengthDelimited(payload, ref offset);
                var metric = DecodeMetric(metricBytes);
                if (metric is not null) result.Add(metric);
            }
            else
            {
                SkipField(payload, ref offset, wire);
            }
        }
        return result;
    }

    private static byte[] EncodePayload(DateTimeOffset timestamp, long sequenceNumber, IReadOnlyList<MetricValue> metrics)
    {
        using var payload = new MemoryStream();
        WriteVarintField(payload, 1, (ulong)timestamp.ToUnixTimeMilliseconds());
        foreach (var value in metrics)
        {
            using var metric = new MemoryStream();
            WriteStringField(metric, 1, value.MetricName);
            WriteVarintField(metric, 3, (ulong)value.Timestamp.ToUnixTimeMilliseconds());
            WriteVarintField(metric, 4, MapDataType(value.DataType));
            WriteDoubleField(metric, 13, value.Value);
            WriteBytesField(payload, 2, metric.ToArray());
        }
        WriteVarintField(payload, 3, unchecked((ulong)sequenceNumber));
        return payload.ToArray();
    }

    private static MetricValue? DecodeMetric(ReadOnlySpan<byte> metric)
    {
        var offset = 0;
        string? name = null;
        double value = 0;
        long timestampMs = 0;
        uint dataType = DoubleDataType;
        var hasValue = false;

        while (offset < metric.Length)
        {
            var key = ReadVarint(metric, ref offset);
            var field = (int)(key >> 3);
            var wire = (int)(key & 7);
            switch (field)
            {
                case 1 when wire == 2:
                    name = Encoding.UTF8.GetString(ReadLengthDelimited(metric, ref offset));
                    break;
                case 3 when wire == 0:
                    timestampMs = checked((long)ReadVarint(metric, ref offset));
                    break;
                case 4 when wire == 0:
                    dataType = checked((uint)ReadVarint(metric, ref offset));
                    break;
                case 13 when wire == 1:
                    EnsureAvailable(metric, offset, 8);
                    var bits = BinaryPrimitives.ReadInt64LittleEndian(metric.Slice(offset, 8));
                    value = BitConverter.Int64BitsToDouble(bits);
                    offset += 8;
                    hasValue = true;
                    break;
                default:
                    SkipField(metric, ref offset, wire);
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(name) || !hasValue) return null;
        return new MetricValue
        {
            MetricName = name,
            Value = value,
            Timestamp = timestampMs > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(timestampMs) : DateTimeOffset.UtcNow,
            DataType = MapDataType(dataType)
        };
    }

    private static uint MapDataType(string? dataType) => dataType?.Trim().ToLowerInvariant() switch
    {
        "float" => 9,
        "boolean" or "bool" => 11,
        "string" => 12,
        "datetime" => 13,
        _ => DoubleDataType
    };

    private static string MapDataType(uint dataType) => dataType switch
    {
        9 => "Float",
        11 => "Boolean",
        12 => "String",
        13 => "DateTime",
        _ => "Double"
    };

    private static void WriteKey(Stream stream, int field, int wire) => WriteVarint(stream, (ulong)((field << 3) | wire));

    private static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteKey(stream, field, 0);
        WriteVarint(stream, value);
    }

    private static void WriteStringField(Stream stream, int field, string value) =>
        WriteBytesField(stream, field, Encoding.UTF8.GetBytes(value ?? string.Empty));

    private static void WriteBytesField(Stream stream, int field, byte[] value)
    {
        WriteKey(stream, field, 2);
        WriteVarint(stream, (ulong)value.Length);
        stream.Write(value);
    }

    private static void WriteDoubleField(Stream stream, int field, double value)
    {
        WriteKey(stream, field, 1);
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, BitConverter.DoubleToInt64Bits(value));
        stream.Write(bytes);
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> input, ref int offset)
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            EnsureAvailable(input, offset, 1);
            var b = input[offset++];
            value |= (ulong)(b & 0x7f) << shift;
            if ((b & 0x80) == 0) return value;
        }
        throw new FormatException("Malformed protobuf varint.");
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> input, ref int offset)
    {
        var length = checked((int)ReadVarint(input, ref offset));
        EnsureAvailable(input, offset, length);
        var slice = input.Slice(offset, length);
        offset += length;
        return slice;
    }

    private static void SkipField(ReadOnlySpan<byte> input, ref int offset, int wire)
    {
        switch (wire)
        {
            case 0: _ = ReadVarint(input, ref offset); break;
            case 1: EnsureAvailable(input, offset, 8); offset += 8; break;
            case 2:
                var length = checked((int)ReadVarint(input, ref offset));
                EnsureAvailable(input, offset, length); offset += length; break;
            case 5: EnsureAvailable(input, offset, 4); offset += 4; break;
            default: throw new FormatException($"Unsupported protobuf wire type {wire}.");
        }
    }

    private static void EnsureAvailable(ReadOnlySpan<byte> input, int offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > input.Length)
            throw new FormatException("Truncated Sparkplug protobuf payload.");
    }
}

public sealed class MetricValue
{
    public string MetricName { get; set; } = string.Empty;
    public double Value { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string DataType { get; set; } = "Double";
}

public sealed class MetricDefinition
{
    public string MetricName { get; set; } = string.Empty;
    public string DataType { get; set; } = "Double";
    public double? MinValue { get; set; }
    public double? MaxValue { get; set; }
    public string? Unit { get; set; }
    public string? Description { get; set; }
}
