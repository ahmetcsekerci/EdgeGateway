namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir etiketin (tag) zaman damgalı, sayısal değerini taşıyan değişmez (readonly) yapı.
/// Veri hattında adaptörlerden işlem hattına akan temel veri birimidir.
/// </summary>
public readonly struct TagValue
{
    /// <summary>Etiketin benzersiz tanımlayıcısı (örn. "Silo1.Temp").</summary>
    public string TagId { get; }

    /// <summary>Değerin üretildiği zaman damgası.</summary>
    public DateTimeOffset Timestamp { get; }

    /// <summary>Etiketin sayısal değeri.</summary>
    public double Value { get; }

    /// <summary>Değerin veri kalite göstergesi.</summary>
    public Quality Quality { get; }

    /// <summary>Yapıcı: tüm alanları doldurur.</summary>
    public TagValue(string tagId, DateTimeOffset timestamp, double value, Quality quality = Quality.Good)
    {
        TagId = tagId;
        Timestamp = timestamp;
        Value = value;
        Quality = quality;
    }
}
