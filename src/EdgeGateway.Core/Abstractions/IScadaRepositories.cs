using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>SCADA ekran/pano düzenlerinin kalıcılık sözleşmesi.</summary>
public interface IScadaLayoutRepository
{
    /// <summary>Tüm düzenleri döndürür; <paramref name="type"/> verilirse filtreler.</summary>
    Task<List<ScadaLayout>> GetAllAsync(string? type = null, CancellationToken ct = default);

    Task<ScadaLayout?> GetByIdAsync(string id, CancellationToken ct = default);

    /// <summary>Belirtilen tipin varsayılan düzenini döndürür (yoksa ilk kayıt).</summary>
    Task<ScadaLayout?> GetDefaultAsync(string type, CancellationToken ct = default);

    /// <summary>Düzeni ekler veya günceller (upsert).</summary>
    Task<ScadaLayout> SaveAsync(ScadaLayout layout, CancellationToken ct = default);

    Task<bool> DeleteAsync(string id, CancellationToken ct = default);

    /// <summary>Bir düzeni kendi tipi içinde varsayılan yapar (diğerlerini temizler).</summary>
    Task<bool> SetDefaultAsync(string id, CancellationToken ct = default);
}

/// <summary>SCADA alarm kuralı ve olay kalıcılığı.</summary>
public interface IScadaAlarmRepository
{
    // --- Kurallar ---
    Task<List<ScadaAlarmRule>> GetRulesAsync(CancellationToken ct = default);
    Task<List<ScadaAlarmRule>> GetEnabledRulesAsync(CancellationToken ct = default);
    Task<ScadaAlarmRule?> GetRuleByIdAsync(string id, CancellationToken ct = default);
    Task<ScadaAlarmRule> SaveRuleAsync(ScadaAlarmRule rule, CancellationToken ct = default);
    Task<bool> DeleteRuleAsync(string id, CancellationToken ct = default);

    // --- Olaylar ---
    /// <summary>Bir kural için hâlâ aktif olan olayı döndürür (yoksa null).</summary>
    Task<ScadaAlarmEvent?> GetOpenEventAsync(string ruleId, CancellationToken ct = default);

    /// <summary>
    /// Henüz tamamlanmamış alarm yaşam döngülerini döndürür
    /// (ActiveUnack, ActiveAck, ClearedUnack). Yeniden başlatma veya HA devralma
    /// sonrasında onaylanmış ancak hâlâ aktif alarmlar da açık kabul edilmelidir;
    /// yalnızca ClearedAck yeni bir ilk tetikleme kenarı için yeniden silahlanmıştır.
    /// </summary>
    Task<List<ScadaAlarmEvent>> GetOpenLifecycleEventsAsync(CancellationToken ct = default);

    Task<long> InsertEventAsync(ScadaAlarmEvent evt, CancellationToken ct = default);

    /// <summary>
    /// Toplu alarm olayı ekleme — tüm olaylar tek bir işlem (transaction)
    /// içinde yazılır. Yüksek hacimli alarm patlamalarında WAL batching sağlar.
    /// </summary>
    Task InsertEventsBatchAsync(IReadOnlyList<ScadaAlarmEvent> events, CancellationToken ct = default);

    Task<bool> UpdateEventStateAsync(ScadaAlarmEvent evt, CancellationToken ct = default);

    /// <summary>
    /// Titreşen (chattering) bir alarm döngüsünde mevcut olayın
    /// <c>last_occurrence_time</c> ve <c>occurrence_count</c> alanlarını
    /// günceller. Yeni olay eklemez, yalnızca sayacı ilerletir.
    /// ISA-18.2 titreşim bastırma için kullanılır.
    /// </summary>
    Task<bool> UpdateOccurrenceAsync(long eventId, DateTimeOffset lastOccurrenceTime, int occurrenceCount, CancellationToken ct = default);

    /// <summary>
    /// Toplu durum güncellemesi — tek işlem içinde birden çok olayın
    /// durumunu, silinme ve onay zamanlarını günceller.
    /// </summary>
    Task BulkUpdateEventStatesAsync(IReadOnlyList<ScadaAlarmEvent> events, CancellationToken ct = default);

    /// <summary>Aktif (devam eden) alarmlar — en kritik ve en yeni önce.</summary>
    Task<List<ScadaAlarmEvent>> GetActiveEventsAsync(CancellationToken ct = default);

    /// <summary>Geçmiş dâhil tüm olaylar.</summary>
    Task<List<ScadaAlarmEvent>> GetEventHistoryAsync(int limit = 200, CancellationToken ct = default);

    Task<ScadaAlarmEvent?> GetEventByIdAsync(long id, CancellationToken ct = default);

    /// <summary>Bir olayı onaylar; durum ActiveUnack→ActiveAck / ClearedUnack→ClearedAck.</summary>
    Task<ScadaAlarmEvent?> AcknowledgeAsync(long id, string? acknowledgedBy, CancellationToken ct = default);

    /// <summary>Onaylanmamış tüm olayları toplu onaylar; onaylanan sayısını döndürür.</summary>
    Task<int> AcknowledgeAllAsync(string? acknowledgedBy, CancellationToken ct = default);

    Task<AlarmSummary> GetSummaryAsync(CancellationToken ct = default);

    // --- Shelving (Rafa Kaldırma) ---

    /// <summary>
    /// Aktif alarmı belirtilen süreyle rafa kaldırır.
    /// Raf süresince alarm banner'da gösterilmez ve yeni tetikleme yapılmaz.
    /// Süre dolduğunda alarm tekrar görünür hale gelir.
    /// </summary>
    Task<bool> ShelveAsync(long eventId, DateTimeOffset until, string? shelvedBy, string? reason, CancellationToken ct = default);

    /// <summary>Rafa kaldırmayı manuel olarak kaldırır.</summary>
    Task<bool> UnshelveAsync(long eventId, CancellationToken ct = default);

    /// <summary>Süresi dolmuş rafa kaldırmaları temizler, etkilenen olayları döndürür.</summary>
    Task<List<ScadaAlarmEvent>> ClearExpiredShelvesAsync(CancellationToken ct = default);

    // --- Suppression (Bastırma) ---

    /// <summary>
    /// Bir alarm kuralını belirtilen süreyle bastırır.
    /// Bastırma süresince kurala ait yeni olay tetiklenmez.
    /// Bakım çalışmaları sırasında yanlış alarm yağmurunu önler.
    /// </summary>
    Task<bool> SuppressRuleAsync(
        string ruleId,
        DateTimeOffset until,
        string? suppressedBy,
        string? reason,
        CancellationToken ct = default);

    /// <summary>Kural bastırmasını manuel olarak kaldırır.</summary>
    Task<bool> UnsuppressRuleAsync(string ruleId, CancellationToken ct = default);

    /// <summary>Süresi dolmuş bastırmaları temizler, etkilenen kural ID'lerini döndürür.</summary>
    Task<List<string>> ClearExpiredSuppressionsAsync(CancellationToken ct = default);
}

/// <summary>SMTP ayarlarının kalıcılığı.</summary>
public interface ISmtpSettingsRepository
{
    Task<SmtpSettings> GetAsync(CancellationToken ct = default);

    /// <summary>
    /// Ayarları kaydeder. <paramref name="plainPassword"/> null ise mevcut
    /// şifreli parola korunur (UI parolayı geri göndermez).
    /// </summary>
    Task<SmtpSettings> SaveAsync(SmtpSettings settings, string? plainPassword, CancellationToken ct = default);

    /// <summary>Gönderim için çözülmüş (açık) parolayı döndürür.</summary>
    Task<string> GetDecryptedPasswordAsync(CancellationToken ct = default);
}
