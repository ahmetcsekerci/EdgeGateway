namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir alarm kuralı tanımı. Etiket bazında eşik, oran veya durum tabanlı
/// koşulları değerlendirir ve belirli bir önem seviyesinde alarm üretir.
/// </summary>
public sealed class AlarmRule
{
    /// <summary>Benzersiz tanımlayıcı.</summary>
    public long Id { get; set; }

    /// <summary>Kuralın uygulanacağı etiket kimliği (örn. "Pump1.Vibration").</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>İnsan tarafından okunabilir kural adı.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Kural türü: Threshold (eşik), RateOfChange (değişim hızı), State (durum).</summary>
    public string ConditionType { get; set; } = "Threshold"; // Threshold | RateOfChange | State

    /// <summary>Operatör: GreaterThan, LessThan, Equals, GreaterThanOrEqual, LessThanOrEqual.</summary>
    public string Operator { get; set; } = "GreaterThan";

    /// <summary>Eşik/sınır değeri.</summary>
    public double Threshold { get; set; }

    /// <summary>Alarmın susturulması için gereken histerezis (geri dönüş aralığı).</summary>
    public double Hysteresis { get; set; }

    /// <summary>Alarm tetiklenmeden önce koşulun bu saniye boyunca sürekli geçerli olması gerekir.</summary>
    public int DelaySeconds { get; set; }

    /// <summary>Önem seviyesi: Info=0, Warning=1, Critical=2.</summary>
    public int Severity { get; set; } = 1; // 0=Info, 1=Warning, 2=Critical

    /// <summary>Kuralın etkin olup olmadığı.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Opsiyonel açıklama / not.</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Oluşturulma zamanı.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Güncellenme zamanı.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}