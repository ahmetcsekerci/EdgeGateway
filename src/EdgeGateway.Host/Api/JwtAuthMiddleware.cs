using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace EdgeGateway.Host.Api;

/// <summary>
/// JWT (HS256) Doğrulama Middleware'i.
/// /api/private/*, /api/admin/*, /metrics rotalarını ve denetim gerektiren
/// supervisory-control uç noktalarını (etiket yazma) korur.
/// Token, Authorization: Bearer &lt;token&gt; başlığından alınır.
///
/// GÜVENLİK: Etiket yazma uç noktası (POST /api/tags/{id}/write) hem geçerli
/// bir token (aksi halde 401) hem de en az Operator RBAC rolü (aksi halde 403)
/// gerektirir. Kimlik, gövdeden DEĞİL doğrulanmış JWT'den alınır — böylece
/// denetim izi (tag_write_logs) kurcalamaya kapalı olur.
/// </summary>
public sealed class JwtAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<JwtAuthMiddleware> _logger;
    private readonly string _secret;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly PathString[] _protectedPaths;

    public JwtAuthMiddleware(
        RequestDelegate next,
        IConfiguration configuration,
        ILogger<JwtAuthMiddleware> logger)
    {
        _next = next;
        _logger = logger;

        // Boş dizge (tanımsız ortam değişkeni) null değildir — '??' onu yakalamaz
        // ve sıfır uzunluklu anahtar token doğrulamasını çökertir.
        static string Or(string? value, string fallback)
            => string.IsNullOrWhiteSpace(value) ? fallback : value;

        var jwtSection = configuration.GetSection("Jwt");
        _secret = Or(jwtSection["Secret"], "EdgeGateway-DefaultSecret-ChangeMe!");
        _issuer = Or(jwtSection["Issuer"], "EdgeGateway");
        _audience = Or(jwtSection["Audience"], "EdgeGatewayApi");

        _protectedPaths =
        [
            "/api/private",
            "/metrics",
            "/api/admin"
        ];
    }

    /// <summary>
    /// Belirli bir RBAC rol seviyesi gerektiren uç noktayı belirler.
    /// Yalnızca prefix eşleşmesiyle çözülemeyen (yöntem + kalıp) durumlar için.
    /// Şu an: POST /api/tags/{id}/write → en az Operator.
    /// </summary>
    private static RbacRoleLevel? RequiredRoleFor(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return null;
        }

        // Beklenen: /api/tags/<uzun sayı>/write
        var segments = context.Request.Path.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (segments is { Length: 4 }
            && segments[0].Equals("api", StringComparison.OrdinalIgnoreCase)
            && segments[1].Equals("tags", StringComparison.OrdinalIgnoreCase)
            && segments[3].Equals("write", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(segments[2], out _))
        {
            return RbacRoleLevel.Operator;
        }

        return null;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        // Rol gerektiren uç nokta mı? (örn. etiket yazma → Operator)
        var requiredRole = RequiredRoleFor(context);
        var requiresAuth = requiredRole is not null || _protectedPaths.Any(p => path.StartsWithSegments(p));

        if (!requiresAuth)
        {
            await _next(context);
            return;
        }

        var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("JWT doğrulama başarısız: Eksik Authorization başlığı. Path: {Path}", path);
            context.Response.StatusCode = 401;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Missing Bearer token.\"}");
            return;
        }

        var token = authHeader["Bearer ".Length..].Trim();
        try
        {
            var tokenHandler = new JwtSecurityTokenHandler();
            // Claim adlarını KORU: "sub"/"role" varsayılan haritalamayla
            // uzun URI'lere dönüştürülmesin — RBAC ve kimlik çıkarımı ham
            // claim adlarına dayanır.
            tokenHandler.InboundClaimTypeMap.Clear();
            var key = Encoding.UTF8.GetBytes(_secret);

            var principal = tokenHandler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = true,
                ValidIssuer = _issuer,
                ValidateAudience = true,
                ValidAudience = _audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            }, out _);

            context.User = principal;

            // --- RBAC rol denetimi ---
            if (requiredRole is { } minLevel)
            {
                var userLevel = RbacRoles.ToLevel(principal.FindFirstValue("role"));
                if (userLevel < minLevel)
                {
                    _logger.LogWarning(
                        "RBAC reddi: {User} rolü ({Role}) '{Path}' için yetersiz (gerekli: {Required}).",
                        JwtIdentity.ResolveUser(principal), userLevel, path, minLevel);
                    context.Response.StatusCode = 403;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(
                        "{\"error\":\"Forbidden: bu işlem için yetersiz rol (Operator gerekli).\"}");
                    return;
                }
            }

            _logger.LogDebug("JWT doğrulama başarılı. Path: {Path}, User: {User}",
                path, JwtIdentity.ResolveUser(principal));
        }
        catch (SecurityTokenExpiredException)
        {
            _logger.LogWarning("JWT doğrulama başarısız: Token süresi dolmuş. Path: {Path}", path);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Token expired.\"}");
            return;
        }
        catch (SecurityTokenException ex)
        {
            _logger.LogWarning(ex, "JWT doğrulama başarısız: Geçersiz token. Path: {Path}", path);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Invalid token.\"}");
            return;
        }

        await _next(context);
    }
}

/// <summary>
/// Doğrulanmış bir <see cref="ClaimsPrincipal"/>'dan denetim izinde kullanılacak
/// kullanıcı kimliğini çıkarır. Gövdeden gelen bir değere ASLA güvenilmez.
/// Öncelik: sub → display_name → name → NameIdentifier → Identity.Name.
/// </summary>
public static class JwtIdentity
{
    public static string ResolveUser(ClaimsPrincipal? principal)
    {
        if (principal is null)
        {
            return "unknown";
        }

        var candidates = new[]
        {
            principal.FindFirstValue("sub"),
            principal.FindFirstValue("display_name"),
            principal.FindFirstValue("name"),
            principal.FindFirstValue(ClaimTypes.NameIdentifier),
            principal.FindFirstValue(ClaimTypes.Name),
            principal.Identity?.Name,
        };

        return Array.Find(candidates, c => !string.IsNullOrWhiteSpace(c)) ?? "unknown";
    }

    /// <summary>Doğrulanmış principal'ın RBAC rol adı (yoksa "viewer").</summary>
    public static string ResolveRole(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue("role") ?? RbacRoles.Viewer;
}

/// <summary>
/// JwtAuthMiddleware için extension metodu.
/// </summary>
public static class JwtAuthMiddlewareExtensions
{
    public static IApplicationBuilder UseJwtAuth(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<JwtAuthMiddleware>();
    }
}