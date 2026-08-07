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

    private static UserDto ToDto(UserAccount u) => new()
    {
        Id = u.Id,
        Username = u.Username,
        FullName = u.FullName,
        Role = u.Role,
        Enabled = u.Enabled,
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

        await repo.UpdateAsync(id, (request.FullName ?? string.Empty).Trim(), role, request.Enabled, ct);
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
    public DateTimeOffset? LastLogin { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class CreateUserRequest
{
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? FullName { get; set; }
    public string? Role { get; set; }
}

public sealed class UpdateUserRequest
{
    public string? FullName { get; set; }
    public string? Role { get; set; }
    public bool Enabled { get; set; } = true;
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
