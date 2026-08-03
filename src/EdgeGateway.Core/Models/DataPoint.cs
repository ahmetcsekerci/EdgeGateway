namespace EdgeGateway.Core.Models;

/// <summary>
/// Zaman serisi grafikleri için tek bir veri noktası (zaman damgası + değer).
/// </summary>
public sealed class DataPoint
{
    /// <summary>Veri noktasının zaman damgası.</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Veri noktasının değeri.</summary>
    public double Value { get; set; }
}
