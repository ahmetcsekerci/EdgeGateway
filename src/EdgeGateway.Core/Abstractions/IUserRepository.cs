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

    /// <summary>Ad, rol ve etkin durumunu günceller (parola/kullanıcı adı hariç).</summary>
    Task<bool> UpdateAsync(long id, string fullName, string role, bool enabled, CancellationToken ct = default);

    /// <summary>Parola özetini değiştirir.</summary>
    Task<bool> SetPasswordHashAsync(long id, string passwordHash, CancellationToken ct = default);

    Task<bool> DeleteAsync(long id, CancellationToken ct = default);

    /// <summary>Son giriş zaman damgasını günceller.</summary>
    Task TouchLastLoginAsync(long id, DateTimeOffset when, CancellationToken ct = default);
}
