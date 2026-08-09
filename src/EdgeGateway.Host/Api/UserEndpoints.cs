using System.Linq;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Core.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Kullanıcı yönetimi REST uç noktaları (<c>/api/admin/users</c>).
///
/// GÜVENLİK: <see cref="JwtAuthMiddleware"/> tarafından korunur —
///   • GET (listeleme)          → en az Supervisor
///   • POST / PUT / DELETE       → yalnızca Admin
/// Parola özetleri asla döndürülmez (yalnızca <see cref="UserDto"/> döner).
/// </summary>
public static class UserEndpoints
{
    public static void MapUserAdminApi(this WebApplication app)
    {
        var users = app.MapGroup("/api/admin/users");
        users.MapGet("/", GetUsers);
        users.MapPost("/", CreateUser);
        users.MapPut("/{id:long}", UpdateUser);
        users.MapPost("/{id:long}/password", ResetPassword);
        users.MapDelete("/{id:long}", DeleteUser);
    }

    /// <summary>
    /// Kullanıcı dizini — TÜM roller (Viewer+) erişebilir. Organizasyon şeması
    /// için etkin kullanıcıların düz üst/alt hiyerarşisini döndürür.
    /// (Yetki <see cref="JwtAuthMiddleware"/> tarafından "/api/users" → Viewer olarak uygulanır.)
    /// </summary>
    public static void MapUserDirectoryApi(this WebApplication app)
    {
        app.MapGet("/api/users/org-chart", GetOrgChart);
    }

    private static async Task<IResult> GetOrgChart(IUserRepository repo, CancellationToken ct)
    {
        var all = await repo.GetAllAsync(ct);
        var active = all.Where(u => u.Enabled).ToList();
        var activeIds = active.Select(u => u.Id).ToHashSet();

        // Yönetici artık etkin değilse (silinmiş/pasif) düğüm köke yükselir.
        var reportCounts = active
            .Where(u => u.ManagerId is { } m && activeIds.Contains(m))
            .GroupBy(u => u.ManagerId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var nodes = active.Select(u => new OrgChartNode
        {
            Id = u.Id,
            Name = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName,
            Username = u.Username,
            Role = u.Role,
            Email = u.Email,
            Phone = u.Phone,
            ManagerId = u.ManagerId is { } m && activeIds.Contains(m) ? u.ManagerId : null,
            DirectReportsCount = reportCounts.TryGetValue(u.Id, out var c) ? c : 0,
        }).ToList();

        return Results.Ok(nodes);
    }

    private static UserDto ToDto(UserAccount u) => new()
    {
        Id = u.Id,
        Username = u.Username,
        FullName = u.FullName,
        Role = u.Role,
        Enabled = u.Enabled,
        Email = u.Email,
        Phone = u.Phone,
        ManagerId = u.ManagerId,
        ReceiveAlarmEmails = u.ReceiveAlarmEmails,
        LastLogin = u.LastLogin,
        CreatedAt = u.CreatedAt,
    };

    private static async Task<IResult> GetUsers(IUserRepository repo, CancellationToken ct)
    {
        var users = await repo.GetAllAsync(ct);
        return Results.Ok(users.Select(ToDto).ToList());
    }

    private static async Task<IResult> CreateUser(
        IUserRepository repo, CreateUserRequest request, CancellationToken ct)
    {
        var username = (request.Username ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(username))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Kullanıcı adı zorunludur." });
        }
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 4)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Parola en az 4 karakter olmalıdır." });
        }

        var role = NormalizeRole(request.Role);
        if (role is null)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz rol." });
        }

        var email = (request.Email ?? string.Empty).Trim();
        if (!IsValidEmail(email))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçerli bir e-posta adresi zorunludur." });
        }

        // Yönetici belirtilmişse gerçekten var olmalı.
        if (request.ManagerId is { } mgr && await repo.GetByIdAsync(mgr, ct) is null)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Seçilen yönetici bulunamadı." });
        }

        if (await repo.GetByUsernameAsync(username, ct) is not null)
        {
            return Results.Conflict(new ErrorResponse { Error = "Bu kullanıcı adı zaten mevcut." });
        }

        var user = new UserAccount
        {
            Username = username,
            PasswordHash = PasswordHasher.Hash(request.Password),
            FullName = (request.FullName ?? string.Empty).Trim(),
            Role = role,
            Enabled = true,
            Email = email,
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            ManagerId = request.ManagerId,
            ReceiveAlarmEmails = request.ReceiveAlarmEmails,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        user.Id = await repo.CreateAsync(user, ct);

        return Results.Created($"/api/admin/users/{user.Id}", ToDto(user));
    }

    private static async Task<IResult> UpdateUser(
        IUserRepository repo, long id, UpdateUserRequest request, CancellationToken ct)
    {
        var existing = await repo.GetByIdAsync(id, ct);
        if (existing is null) return Results.NotFound();

        var role = NormalizeRole(request.Role);
        if (role is null)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz rol." });
        }

        // Güncellemede e-posta biçimi yalnızca doluysa doğrulanır. Boş bırakılmasına
        // izin verilir; böylece e-postası olmayan eski hesaplar (ör. varsayılan admin)
        // etkinleştir/pasifleştir gibi işlemlerle kilitlenmez. Yeni kullanıcılarda
        // e-posta zorunludur (bkz. CreateUser).
        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length > 0 && !IsValidEmail(email))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçerli bir e-posta adresi giriniz." });
        }

        // Kendini yönetici seçme döngüsü engellenir.
        if (request.ManagerId == id)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Bir kullanıcı kendisinin yöneticisi olamaz." });
        }
        if (request.ManagerId is { } mgr && await repo.GetByIdAsync(mgr, ct) is null)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Seçilen yönetici bulunamadı." });
        }

        // Son etkin admin'i devre dışı bırakma / rütbesini düşürme kilitlenmeyi
        // önlemek için engellenir.
        var wouldBeAdmin = role == RbacRoles.Admin && request.Enabled;
        if (!wouldBeAdmin && existing.Role == RbacRoles.Admin && existing.Enabled)
        {
            if (await CountOtherEnabledAdmins(repo, id, ct) == 0)
            {
                return Results.BadRequest(new ErrorResponse
                {
                    Error = "Son etkin yönetici devre dışı bırakılamaz veya rütbesi düşürülemez.",
                });
            }
        }

        await repo.UpdateAsync(
            id, (request.FullName ?? string.Empty).Trim(), role, request.Enabled,
            email, string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            request.ManagerId, request.ReceiveAlarmEmails, ct);
        var updated = await repo.GetByIdAsync(id, ct);
        return updated is null ? Results.NotFound() : Results.Ok(ToDto(updated));
    }

    private static async Task<IResult> ResetPassword(
        IUserRepository repo, long id, ResetPasswordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 4)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Parola en az 4 karakter olmalıdır." });
        }
        var existing = await repo.GetByIdAsync(id, ct);
        if (existing is null) return Results.NotFound();

        await repo.SetPasswordHashAsync(id, PasswordHasher.Hash(request.Password), ct);
        return Results.Ok(new MessageResponse { Message = "Parola güncellendi." });
    }

    private static async Task<IResult> DeleteUser(IUserRepository repo, long id, CancellationToken ct)
    {
        var existing = await repo.GetByIdAsync(id, ct);
        if (existing is null) return Results.NotFound();

        if (existing.Role == RbacRoles.Admin && existing.Enabled &&
            await CountOtherEnabledAdmins(repo, id, ct) == 0)
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = "Son etkin yönetici silinemez.",
            });
        }

        await repo.DeleteAsync(id, ct);
        return Results.NoContent();
    }

    private static async Task<int> CountOtherEnabledAdmins(
        IUserRepository repo, long excludeId, CancellationToken ct)
    {
        var all = await repo.GetAllAsync(ct);
        return all.Count(u => u.Id != excludeId && u.Enabled && u.Role == RbacRoles.Admin);
    }

    private static string? NormalizeRole(string? role)
    {
        var r = (role ?? string.Empty).Trim().ToLowerInvariant();
        return RbacRoles.All.Contains(r) ? r : null;
    }

    /// <summary>Basit ama sağlam e-posta biçim doğrulaması (boş = geçersiz).</summary>
    private static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }
        try
        {
            var addr = new System.Net.Mail.MailAddress(email.Trim());
            return addr.Address == email.Trim() && email.Contains('.', StringComparison.Ordinal);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

// ─────────────────────────────────────────── DTO'lar

/// <summary>Kullanıcı hesabının kablo formatı (parola içermez).</summary>
public sealed class UserDto
{
    public long Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Role { get; set; } = "viewer";
    public bool Enabled { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public long? ManagerId { get; set; }
    public bool ReceiveAlarmEmails { get; set; } = true;
    public DateTimeOffset? LastLogin { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CreateUserRequest
{
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FullName { get; set; }
    public string? Role { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public long? ManagerId { get; set; }
    public bool ReceiveAlarmEmails { get; set; } = true;
}

public sealed class UpdateUserRequest
{
    public string? FullName { get; set; }
    public string? Role { get; set; }
    public bool Enabled { get; set; } = true;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public long? ManagerId { get; set; }
    public bool ReceiveAlarmEmails { get; set; } = true;
}

/// <summary>
/// Organizasyon şeması düğümü — düz üst/alt (parent-child) yapı.
/// <see cref="ManagerId"/> null ise kök (üst yönetim).
/// </summary>
public sealed class OrgChartNode
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = "viewer";
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public long? ManagerId { get; set; }
    public int DirectReportsCount { get; set; }
}

public sealed class ResetPasswordRequest
{
    public string? Password { get; set; }
}

/// <summary>Basit başarı mesajı yanıtı (AOT güvenli).</summary>
public sealed class MessageResponse
{
    public string Message { get; set; } = string.Empty;
}
