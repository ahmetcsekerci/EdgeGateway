namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir tablo için yedekleme/senkronizasyon durumunu tutan kayıt.
/// <c>SyncStatus</c> tablosundaki bir satıra karşılık gelir.
/// </summary>
public class SyncStatusRecord
{
    /// <summary>Durumun izlendiği tablo adı (örn. "SensorData").</summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>Hedefe en son onaylanan (acknowledged) verinin zaman damgası.</summary>
    public DateTimeOffset? LastAcknowledgedTimestamp { get; set; }

    /// <summary>En son senkronizasyon denemesinin yapıldığı zaman.</summary>
    public DateTimeOffset? LastSyncAttempt { get; set; }

    /// <summary>En son senkronizasyon denemesinin başarılı olup olmadığı.</summary>
    public bool LastSyncSuccess { get; set; }
}
