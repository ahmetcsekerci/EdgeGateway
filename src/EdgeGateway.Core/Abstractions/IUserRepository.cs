using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>Kullanıcı hesabı deposu (RBAC).</summary>
public interface IUserRepository
{
    Task<List<UserAccount>> GetAllAsync(CancellationToken ct = default);

    Task<UserAccount?> GetByIdAsync(long id, CancellationToken ct = default);

    Task<UserAccount?> GetByUsernameAsync(string username, CancellationToken ct = default);

    Task<long> CountAsync(CancellationToken ct = default);

    /// <summary>Yeni kullanıcı ekler ve satır kimliğini döner.</summary>
    Task<long> CreateAsync(UserAccount user, CancellationToken ct = default);

    /// <summary>
    /// Profil alanlarını günceller (parola/kullanıcı adı hariç): ad, rol, etkin durum,
    /// e-posta, telefon, yönetici ve bildirim tercihi.
    /// </summary>
    Task<bool> UpdateAsync(
        long id, string fullName, string role, bool enabled,
        string email, string? phone, long? managerId, bool receiveAlarmEmails,
        CancellationToken ct = default);

    /// <summary>Updates an account, revokes its sessions, and atomically preserves one enabled administrator.</summary>
    Task<bool> UpdateWithAdminInvariantAsync(
        long id, string fullName, string role, bool enabled,
        string email, string? phone, long? managerId, bool receiveAlarmEmails,
        CancellationToken ct = default);

    /// <summary>
    /// Otomatik alarm/iş emri e-postalarının gönderileceği adresleri döndürür:
    /// etkin (enabled) VE bildirim tercihi açık (receive_alarm_emails) VE e-postası
    /// boş olmayan kullanıcılar.
    /// </summary>
    Task<List<string>> GetNotificationRecipientsAsync(CancellationToken ct = default);

    /// <summary>Parola özetini değiştirir.</summary>
    Task<bool> SetPasswordHashAsync(long id, string passwordHash, CancellationToken ct = default);

    Task<bool> DeleteAsync(long id, CancellationToken ct = default);

    /// <summary>Deletes an account only when doing so cannot remove the final enabled administrator.</summary>
    Task<bool> DeleteWithAdminInvariantAsync(long id, CancellationToken ct = default);

    /// <summary>Son giriş zaman damgasını günceller.</summary>
    Task TouchLastLoginAsync(long id, DateTimeOffset when, CancellationToken ct = default);
}
