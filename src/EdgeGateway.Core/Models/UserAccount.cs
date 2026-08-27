namespace EdgeGateway.Core.Models;

/// <summary>
/// Bir kullanıcı hesabı (RBAC). <see cref="PasswordHash"/> yalnızca depoda
/// tutulur; API yanıtlarında ASLA döndürülmez.
/// </summary>
public sealed class UserAccount
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;

    /// <summary>admin | supervisor | operator | viewer.</summary>
    public string Role { get; set; } = "viewer";

    public bool Enabled { get; set; } = true;

    /// <summary>Incremented on security-sensitive account changes to revoke issued JWTs.</summary>
    public long SecurityVersion { get; set; }

    /// <summary>İletişim e-posta adresi (alarm/iş emri bildirimleri için).</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Opsiyonel cep telefonu numarası.</summary>
    public string? Phone { get; set; }

    /// <summary>Bu kullanıcının yöneticisinin kimliği (users.id). Kök için null.</summary>
    public long? ManagerId { get; set; }

    /// <summary>Alarm/iş emri bildirim e-postalarını alsın mı? (varsayılan: evet).</summary>
    public bool ReceiveAlarmEmails { get; set; } = true;

    public DateTimeOffset? LastLogin { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
