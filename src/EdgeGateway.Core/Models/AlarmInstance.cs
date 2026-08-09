namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir alarm örneği — bir kuralın tetiklenmesiyle oluşan, durumu takip edilen
/// ve onaylanabilen aktif/geçmiş alarm kaydı.
/// </summary>
public sealed class AlarmInstance
{
    /// <summary>Benzersiz tanımlayıcı.</summary>
    public long Id { get; set; }

    /// <summary>Bu alarmı tetikleyen kuralın kimliği.</summary>
    public long RuleId { get; set; }

    /// <summary>İlişkili etiket kimliği.</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>İnsan tarafından okunabilir kural adı (kuraldan kopyalanır).</summary>
    public string RuleName { get; set; } = string.Empty;

    /// <summary>Önem seviyesi: Info=0, Warning=1, Critical=2.</summary>
    public int Severity { get; set; } = 1;

    /// <summary>Alarm durumu: Active, Acknowledged, Cleared.</summary>
    public string State { get; set; } = "Active";

    /// <summary>Tetiklenme anındaki etiket değeri.</summary>
    public double TriggerValue { get; set; }

    /// <summary>Tetiklenme anındaki eşik değeri.</summary>
    public double ThresholdValue { get; set; }

    /// <summary>Alarmın oluştuğu zaman.</summary>
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Alarmın onaylandığı zaman (null = onaylanmadı).</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }

    /// <summary>Alarmı onaylayan kullanıcı (opsiyonel).</summary>
    public string? AcknowledgedBy { get; set; }

    /// <summary>Alarmın temizlendiği (koşulun artık geçerli olmadığı) zaman.</summary>
    public DateTimeOffset? ClearedAt { get; set; }

    /// <summary>ISA-18.2: Alarm geçici olarak askıya alındıysa bitiş zamanı.</summary>
    public DateTimeOffset? ShelvedUntil { get; set; }

    /// <summary>ISA-18.2: Alarmı askıya alan operatör.</summary>
    public string? ShelvedBy { get; set; }

    /// <summary>ISA-18.2: Askıya alma gerekçesi.</summary>
    public string? ShelvedReason { get; set; }

    /// <summary>ISA-18.2: Kural seviyesinde bastırma bitiş zamanı.</summary>
    public DateTimeOffset? SuppressedUntil { get; set; }

    /// <summary>ISA-18.2: Bastırma gerekçesi.</summary>
    public string? SuppressedReason { get; set; }
}