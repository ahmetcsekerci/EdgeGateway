using System.Text;
using System.Text.Json;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Lightweight Sparkplug B payload encoder/decoder for IIoT telemetry.
/// Sparkplug B defines NBIRTH, NDATA, DBIRTH, DDATA message types for
/// MQTT-based industrial data exchange (Eclipse Tahu specification).
/// 
/// Uses Google Protocol Buffers wire format (simplified) for compact payloads.
/// </summary>
public static class SparkplugBEncoder
{
    // Sparkplug B namespace constants
    public const string Namespace = "spBv1.0";

    // Message type identifiers per Sparkplug B spec
    public enum MessageType : byte
    {
        NBIRTH = 0,   // Node Birth — node comes online
        NDEATH = 1,   // Node Death — node goes offline
        NDATA = 2,    // Node Data — periodic telemetry from node
        NCMD = 3,     // Node Command
        DBIRTH = 4,   // Device Birth — device comes online
        DDEATH = 5,   // Device Death — device goes offline
        DDATA = 6,    // Device Data — periodic telemetry from device
        DCMD = 7,     // Device Command
        STATE = 8     // State message
    }

    // ---- Topic structure helpers ----

    /// <summary>
    /// Builds Sparkplug B MQTT topic: namespace/group_id/message_type/edge_node_id[/device_id]
    /// </summary>
    public static string BuildTopic(
        string groupId,
        MessageType messageType,
        string edgeNodeId,
        string? deviceId = null)
    {
        var typeStr = messageType switch
        {
            MessageType.NBIRTH => "NBIRTH",
            MessageType.NDEATH => "NDEATH",
            MessageType.NDATA => "NDATA",
            MessageType.NCMD => "NCMD",
            MessageType.DBIRTH => "DBIRTH",
            MessageType.DDEATH => "DDEATH",
            MessageType.DDATA => "DDATA",
            MessageType.DCMD => "DCMD",
            MessageType.STATE => "STATE",
            _ => "NDATA"
        };

        var topic = $"{Namespace}/{groupId}/{typeStr}/{edgeNodeId}";
        if (!string.IsNullOrEmpty(deviceId))
        {
            topic += $"/{deviceId}";
        }
        return topic;
    }

    // ---- Encoding (Payload creation) ----

    /// <summary>
    /// Encodes a Sparkplug B metric value into the payload format.
    /// Simple key=value JSON for lightweight transmission.
    /// </summary>
    public static byte[] EncodeMetricValue(string metricName, double value, DateTimeOffset timestamp)
    {
        var metric = new
        {
            name = metricName,
            value = value,
            timestamp = timestamp.ToUnixTimeMilliseconds(),
            dataType = "Double"
        };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(metric));
    }

    /// <summary>
    /// Encodes an NDATA/DDATA payload containing multiple metric values.
    /// Payload format: JSON array of {name, value, timestamp, dataType} objects.
    /// </summary>
    public static byte[] EncodeDataPayload(
        string edgeNodeId,
        string? deviceId,
        long sequenceNumber,
        IReadOnlyList<MetricValue> metrics)
    {
        var payload = new
        {
            edgeNodeId = edgeNodeId,
            deviceId = deviceId,
            sequence = sequenceNumber,
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            metrics = metrics.Select(m => new
            {
                name = m.MetricName,
                value = m.Value,
                timestamp = m.Timestamp.ToUnixTimeMilliseconds(),
                dataType = m.DataType
            }).ToArray()
        };

        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
    }

    /// <summary>
    /// Encodes a NBIRTH/DBIRTH (birth certificate) payload.
    /// Contains node/device metadata and metric definitions.
    /// </summary>
    public static byte[] EncodeBirthPayload(
        string edgeNodeId,
        string? deviceId,
        long sequenceNumber,
        IReadOnlyList<MetricDefinition> metricDefinitions)
    {
        var payload = new
        {
            edgeNodeId = edgeNodeId,
            deviceId = deviceId,
            sequence = sequenceNumber,
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            bdSeq = sequenceNumber,
            metrics = metricDefinitions.Select(m => new
            {
                name = m.MetricName,
                dataType = m.DataType,
                minValue = m.MinValue,
                maxValue = m.MaxValue,
                unit = m.Unit,
                description = m.Description
            }).ToArray()
        };

        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
    }

    // ---- Decoding (Payload parsing) ----

    /// <summary>
    /// Decodes a Sparkplug B payload and extracts metric values.
    /// Supports both JSON (modern) and simplified key=value text formats.
    /// </summary>
    public static IReadOnlyList<MetricValue> DecodePayload(byte[] payload)
    {
        var text = Encoding.UTF8.GetString(payload);
        var results = new List<MetricValue>();

        // Try JSON array or object format first
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            // Check if it's a wrapped payload with "metrics" array
            if (root.TryGetProperty("metrics", out var metricsArray) &&
                metricsArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var metric in metricsArray.EnumerateArray())
                {
                    results.Add(ParseMetricElement(metric));
                }
                return results;
            }

            // Plain JSON object with single metric
            if (root.ValueKind == JsonValueKind.Object)
            {
                results.Add(ParseMetricElement(root));
                return results;
            }
        }
        catch (JsonException)
        {
            // Fall through to simple text parsing
        }

        // Simple key=value format (e.g., "temperature=25.5")
        return ParseSimpleKeyValue(text);
    }

    // ---- Helper parsing methods ----

    private static MetricValue ParseMetricElement(JsonElement element)
    {
        var name = element.TryGetProperty("name", out var n) ? n.GetString() ?? "unknown" : "unknown";
        var value = element.TryGetProperty("value", out var v) ? v.GetDouble() : 0.0;
        var timestampMs = element.TryGetProperty("timestamp", out var ts) ? ts.GetInt64() : 0;
        var dataType = element.TryGetProperty("dataType", out var dt) ? dt.GetString() ?? "Double" : "Double";

        return new MetricValue
        {
            MetricName = name,
            Value = value,
            Timestamp = DateTimeOffset.FromUnixTimeMilliseconds(timestampMs),
            DataType = dataType
        };
    }

    private static IReadOnlyList<MetricValue> ParseSimpleKeyValue(string text)
    {
        var results = new List<MetricValue>();
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;

            var name = line[..eq].Trim();
            var valueStr = line[(eq + 1)..].Trim();

            if (double.TryParse(valueStr,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var value))
            {
                results.Add(new MetricValue
                {
                    MetricName = name,
                    Value = value,
                    Timestamp = DateTimeOffset.UtcNow,
                    DataType = "Double"
                });
            }
        }

        return results;
    }
}

// ---- Supporting DTOs ----

/// <summary>A single Sparkplug B metric point.</summary>
public sealed class MetricValue
{
    public string MetricName { get; set; } = string.Empty;
    public double Value { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public string DataType { get; set; } = "Double";
}

/// <summary>Definition of a metric for birth certificates (NBIRTH/DBIRTH).</summary>
public sealed class MetricDefinition
{
    public string MetricName { get; set; } = string.Empty;
    public string DataType { get; set; } = "Double";
    public double? MinValue { get; set; }
    public double? MaxValue { get; set; }
    public string? Unit { get; set; }
    public string? Description { get; set; }
}