namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir tablo için yedekleme/senkronizasyon durumunu tutan kayıt.
/// <c>SyncStatus</c> tablosundaki bir satıra karşılık gelir.
/// </summary>
public class SyncStatusRecord
{
    /// <summary>Durumun izlendiği tablo adı (örn. "SensorData").</summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>
    /// Hedef tarafından kalıcı olarak onaylanan son historian satır kimliği.
    /// Timestamp yerine monoton artan satır kimliği kullanılması aynı zaman damgasına
    /// sahip veya geç ulaşan kayıtların atlanmasını engeller.
    /// </summary>
    public long? LastAcknowledgedId { get; set; }

    /// <summary>
    /// Geriye dönük tanılama için son onaylanan kaydın zaman damgası. Sync cursor olarak
    /// kullanılmaz; gerçek cursor <see cref="LastAcknowledgedId"/> alanıdır.
    /// </summary>
    public DateTimeOffset? LastAcknowledgedTimestamp { get; set; }

    /// <summary>En son senkronizasyon denemesinin yapıldığı zaman.</summary>
    public DateTimeOffset? LastSyncAttempt { get; set; }

    /// <summary>En son senkronizasyon denemesinin başarılı olup olmadığı.</summary>
    public bool LastSyncSuccess { get; set; }

    /// <summary>Safe diagnostic text from the last failed delivery attempt.</summary>
    public string? LastError { get; set; }

    /// <summary>Persisted operational state, such as Idle or RetryPending.</summary>
    public string RetryState { get; set; } = "Waiting";
}
