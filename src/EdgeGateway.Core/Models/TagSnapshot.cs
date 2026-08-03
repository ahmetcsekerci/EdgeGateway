namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir etiketin en son bilinen durumunu temsil eden anlık görüntü.
/// İzleme ekranlarında her etiket için gösterilen canlı değerdir.
/// </summary>
public sealed class TagSnapshot
{
    /// <summary>Etiket tanımı (yapılandırılmışsa).</summary>
    public long? Id { get; set; }

    /// <summary>Etiketin benzersiz tanımlayıcısı.</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>Etiket için görünen ad (tanım varsa).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Etiketin ölçüm birimi (tanım varsa).</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>En son bilinen sayısal değer.</summary>
    public double? Value { get; set; }

    /// <summary>En son değerin zaman damgası.</summary>
    public DateTimeOffset? Timestamp { get; set; }

    /// <summary>En son değerin veri kalitesi.</summary>
    public Quality Quality { get; set; }

    /// <summary>Etiketin yapılandırılmış tanımı olup olmadığı.</summary>
    public bool IsConfigured { get; set; }

    /// <summary>Etiketin toplama için etkin olup olmadığı (tanım varsa).</summary>
    public bool Enabled { get; set; }
}
