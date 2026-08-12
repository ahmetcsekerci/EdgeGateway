namespace EdgeGateway.Core.Models;

/// <summary>
/// Immutable telemetry sample flowing from protocol adapters into the gateway data
/// plane. Source and gateway timestamps are kept separately so clock drift/network
/// delay can be diagnosed without losing the original device timestamp.
/// </summary>
public readonly struct TagValue
{
    public string TagId { get; }

    /// <summary>Backward-compatible alias for the original/source timestamp.</summary>
    public DateTimeOffset Timestamp => SourceTimestamp;

    /// <summary>Timestamp supplied by the device/protocol source.</summary>
    public DateTimeOffset SourceTimestamp { get; }

    /// <summary>Timestamp at which EdgeGateway accepted the sample.</summary>
    public DateTimeOffset GatewayTimestamp { get; }

    public double Value { get; }
    public Quality Quality { get; }
    public QualityReason QualityReason { get; }

    /// <summary>Optional monotonically increasing source sequence, when available.</summary>
    public long? Sequence { get; }

    /// <summary>Adapter/device provenance (for example "PLC-Line-1").</summary>
    public string? Source { get; }

    /// <summary>
    /// Legacy constructor retained for all existing adapters. For locally generated
    /// samples the source and gateway timestamps are equal and no detailed quality
    /// reason is required.
    /// </summary>
    public TagValue(string tagId, DateTimeOffset timestamp, double value, Quality quality = Quality.Good)
        : this(tagId, timestamp, timestamp, value, quality,
            quality == Quality.Good ? QualityReason.None : QualityReason.Unknown,
            sequence: null,
            source: null)
    {
    }

    public TagValue(
        string tagId,
        DateTimeOffset sourceTimestamp,
        DateTimeOffset gatewayTimestamp,
        double value,
        Quality quality = Quality.Good,
        QualityReason qualityReason = QualityReason.None,
        long? sequence = null,
        string? source = null)
    {
        if (string.IsNullOrWhiteSpace(tagId))
            throw new ArgumentException("TagId is required.", nameof(tagId));
        if (quality == Quality.Good && qualityReason != QualityReason.None)
            throw new ArgumentException("Good quality samples cannot carry a failure reason.", nameof(qualityReason));
        if (quality != Quality.Good && qualityReason == QualityReason.None)
            qualityReason = QualityReason.Unknown;

        TagId = tagId;
        SourceTimestamp = sourceTimestamp;
        GatewayTimestamp = gatewayTimestamp;
        Value = value;
        Quality = quality;
        QualityReason = qualityReason;
        Sequence = sequence;
        Source = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
    }

    public TimeSpan TransportDelay => GatewayTimestamp - SourceTimestamp;

    public TagValue MarkStale(DateTimeOffset gatewayTimestamp) =>
        new(TagId, SourceTimestamp, gatewayTimestamp, Value, Quality.Uncertain,
            QualityReason.Stale, Sequence, Source);
}
