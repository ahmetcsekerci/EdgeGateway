using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

/// <summary>Uygulama-içi bildirim deposu (üst çubuk zil merkezi).</summary>
public interface INotificationRepository
{
    /// <summary>Bir kullanıcının bildirimlerini (yeniden eskiye) döner.</summary>
    Task<List<Notification>> GetForUserAsync(string userId, int limit = 50, CancellationToken ct = default);

    /// <summary>Kullanıcının okunmamış bildirim sayısı.</summary>
    Task<int> CountUnreadAsync(string userId, CancellationToken ct = default);

    Task AddAsync(Notification n, CancellationToken ct = default);

    /// <summary>Tek bir bildirimi okundu işaretler (yalnızca sahibi için).</summary>
    Task<bool> AcknowledgeAsync(string id, string userId, CancellationToken ct = default);

    /// <summary>Kullanıcının tüm bildirimlerini okundu işaretler; işaretlenen sayıyı döner.</summary>
    Task<int> AcknowledgeAllAsync(string userId, CancellationToken ct = default);
}
