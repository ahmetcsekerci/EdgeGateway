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

    /// <summary>Önem seviyesi: 0=Info, 1000=Warning, 2000=Critical, 3000=Safety.</summary>
    public int Severity { get; set; } = 1; // 0=Info, 1=Warning, 2=Critical

    /// <summary>Kuralın etkin olup olmadığı.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Opsiyonel açıklama / not.</summary>
    public string Description { get; set; } = string.Empty;

    // ----------------------------------------------------------------
    // Alarm eskalasyon (yükseltme) yapılandırması
    // ----------------------------------------------------------------

    /// <summary>
    /// Eskalasyon etkin mi? false ise alarm süresiz olarak mevcut seviyesinde kalır.
    /// </summary>
    public bool EscalationEnabled { get; set; }

    /// <summary>
    /// Alarm bu süre (saniye) boyunca onaylanmadan (ACK) kalırsa
    /// bir üst seviyeye yükseltilir. 0 = eskalasyon yok.
    /// </summary>
    public int EscalationDelaySeconds { get; set; }

    /// <summary>
    /// Eskalasyon sonrası tekrar bildirim (re-notify) aralığı (saniye).
    /// Alarm onaylanmadığı sürece bu aralıkla operatöre yeniden bildirilir.
    /// 0 = tekrar bildirim yok.
    /// </summary>
    public int ReNotifyIntervalSeconds { get; set; }

    /// <summary>
    /// Maksimum eskalasyon seviyesi. Bu seviyeye ulaşıldığında daha fazla yükseltilmez.
    /// Varsayılan: 3000 (Safety).
    /// </summary>
    public int MaxEscalationSeverity { get; set; } = 3000;

    /// <summary>Oluşturulma zamanı.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Güncellenme zamanı.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}