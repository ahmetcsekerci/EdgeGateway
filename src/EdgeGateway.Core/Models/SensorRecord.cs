namespace EdgeGateway.Core.Models;

/// <summary>
/// <c>SensorData</c> veritabanı tablosunda bir satırı temsil eden kalıcı kayıt.
/// <see cref="Id"/> veritabanında üretildiği için isteğe bağlıdır (opsiyonel).
/// </summary>
public class SensorRecord
{
    /// <summary>Veritabanı tarafından üretilen satır kimliği (opsiyonel).</summary>
    public long? Id { get; set; }

    /// <summary>Etiketin benzersiz tanımlayıcısı.</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>Değerin üretildiği zaman damgası (ISO 8601 metin olarak saklanır).</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Etiketin sayısal değeri.</summary>
    public double Value { get; set; }

    /// <summary>Değerin veri kalite göstergesi (tamsayı olarak saklanır).</summary>
    public Quality Quality { get; set; }

    /// <summary>Kaydın veritabanına yazıldığı zaman.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
