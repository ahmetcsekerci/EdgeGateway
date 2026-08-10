using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace EdgeGateway.Host.Api;

/// <summary>
/// JWT (HS256) Doğrulama Middleware'i.
/// /api/private/*, /api/admin/* rotalarını (geçerli token) ve granüler
/// RBAC gerektiren yazma/yapılandırma uç noktalarını korur. Tanınmayan yeni
/// API mutasyonları güvenli varsayılan olarak Supervisor rolü gerektirir. Token,
/// Authorization: Bearer &lt;token&gt; başlığından alınır.
///
/// GÜVENLİK — rol tabanlı yazma koruması (bkz. <see cref="RequiredRoleFor"/>):
///   • POST /api/tags/{id}/write   → en az Operator
///   • /api/layouts değiştirme     → en az Admin (SCADA düzen düzenleme)
///   • /api/config değiştirme      → en az Supervisor (sistem yapılandırması)
/// Eksik/geçersiz token → 401; yetersiz rol → 403. Salt-okuma (GET) istekleri
/// kısıtlanmaz; Viewer rolü ve anonim kiosk görüntüleme çalışmaya devam eder.
/// Etiket yazma kimliği gövdeden DEĞİL doğrulanmış JWT'den alınır — böylece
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
        _secret = jwtSection["Secret"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(_secret))
        {
            throw new InvalidOperationException("Jwt:Secret must be configured before JWT middleware is created.");
        }
        _issuer = Or(jwtSection["Issuer"], "EdgeGateway");
        _audience = Or(jwtSection["Audience"], "EdgeGatewayApi");

        _protectedPaths =
        [
            "/api/private",
            "/api/admin"
        ];
    }

    /// <summary>
    /// Belirli bir RBAC rol seviyesi gerektiren uç noktayı (yöntem + yol kalıbı)
    /// belirler. Prefix eşleşmesiyle çözülemeyen granüler kurallar burada tanımlanır:
    ///
    ///   POST   /api/tags/{id}/write        → en az Operator (denetimli kontrol yazma)
    ///   POST|PUT|DELETE /api/tags[...]     → en az Supervisor (etiket yönetimi/tarama)
    ///   POST|PUT|DELETE /api/layouts[...]  → en az Admin      (SCADA düzen düzenleme)
    ///   POST|PUT|DELETE /api/config[...]   → en az Supervisor (sistem yapılandırması)
    ///   *      /api/admin/users[...]       → yalnızca Admin   (kullanıcı yönetimi)
    ///
    /// GET istekleri (etiket/düzen/kiosk görüntüleme) kısıtlanmaz — Viewer rolü ve
    /// anonim kiosk görüntüleme çalışmaya devam eder.
    /// </summary>
    private static RbacRoleLevel? RequiredRoleFor(HttpContext context)
    {
        var method = context.Request.Method;
        var segments = context.Request.Path.Value?
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (segments is not { Length: >= 2 }
            || !segments[0].Equals("api", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var resource = segments[1];
        var isMutation = HttpMethods.IsPost(method)
            || HttpMethods.IsPut(method)
            || HttpMethods.IsDelete(method)
            || HttpMethods.IsPatch(method);

        // Login is the only intentionally anonymous API mutation.
        if (resource.Equals("auth", StringComparison.OrdinalIgnoreCase)
            && HttpMethods.IsPost(method)
            && segments.Length == 3
            && segments[2].Equals("login", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (resource.Equals("tags", StringComparison.OrdinalIgnoreCase))
        {
            // Raw historian export can expose production telemetry and perform a
            // comparatively expensive database scan, so it is never a public
            // dashboard read. Export authority matches other supervised data
            // extraction/configuration operations.
            if (HttpMethods.IsGet(method)
                && segments.Length == 5
                && segments[2].Equals("export", StringComparison.OrdinalIgnoreCase)
                && segments[3].Equals("history", StringComparison.OrdinalIgnoreCase)
                && segments[4].Equals("raw", StringComparison.OrdinalIgnoreCase))
            {
                return RbacRoleLevel.Supervisor;
            }

            // Control-write audit data contains operator identities and values.
            if (HttpMethods.IsGet(method)
                && segments.Length >= 3
                && segments[2].Equals("write-logs", StringComparison.OrdinalIgnoreCase))
            {
                return RbacRoleLevel.Supervisor;
            }

            // --- Denetimli kontrol: POST /api/tags/{id:long}/{write|select} → Operator ---
            // (SBO iki adımı da aynı yetki düzeyini gerektirir.)
            if (HttpMethods.IsPost(method)
                && segments.Length == 4
                && (segments[3].Equals("write", StringComparison.OrdinalIgnoreCase)
                    || segments[3].Equals("select", StringComparison.OrdinalIgnoreCase))
                && long.TryParse(segments[2], out _))
            {
                return RbacRoleLevel.Operator;
            }

            // --- Etiket yönetimi (ekle/güncelle/sil/toplu-sil/içe-aktar/tara/ifade)
            //     değiştiren tüm yöntemler → Supervisor. GET (görüntüleme) serbest. ---
            if (isMutation)
            {
                return RbacRoleLevel.Supervisor;
            }
        }

        // --- SCADA düzen düzenleme: /api/layouts değiştiren tüm yöntemler → Admin ---
        if (isMutation && resource.Equals("layouts", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Admin;
        }

        // --- Sistem yapılandırması: okuma dahil tüm /api/config yöntemleri → Supervisor ---
        // Yapılandırma yanıtı parolaları maskelemeye devam etse de ağ adresleri ve
        // operasyon politikaları anonim istemcilere açıklanmaz.
        if (resource.Equals("config", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Supervisor;
        }

        // --- Alarm yaşam döngüsü ---
        // Kural CRUD'u Supervisor, operatör eylemleri (ACK/shelve) Operator ister.
        if (resource.Equals("alarms", StringComparison.OrdinalIgnoreCase) && isMutation)
        {
            return segments.Length >= 3
                && segments[2].Equals("rules", StringComparison.OrdinalIgnoreCase)
                    ? RbacRoleLevel.Supervisor
                    : RbacRoleLevel.Operator;
        }

        if (resource.Equals("alarm-rules", StringComparison.OrdinalIgnoreCase))
        {
            return isMutation ? RbacRoleLevel.Supervisor : RbacRoleLevel.Viewer;
        }

        if (resource.Equals("alarm-events", StringComparison.OrdinalIgnoreCase))
        {
            return isMutation ? RbacRoleLevel.Operator : RbacRoleLevel.Viewer;
        }

        // SMTP endpoints can make outbound network connections and access a stored
        // credential; even reads/tests therefore require configuration authority.
        if (resource.Equals("smtp", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Supervisor;
        }

        // AI operations can consume a billable provider credential and expose plant
        // context, matching the Supervisor-only UI route.
        if (resource.Equals("ai", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Supervisor;
        }

        // Kiosk layouts remain anonymously readable for kiosk runtime, while profile
        // creation/deletion is an administrative design operation.
        if (resource.Equals("kiosk-configs", StringComparison.OrdinalIgnoreCase) && isMutation)
        {
            return RbacRoleLevel.Admin;
        }

        // --- Adaptör sağlama & tanılama: /api/adapters (test, apply, reconnect) → Supervisor ---
        // Adaptör yapılandırması sistem yapılandırmasıyla aynı seviyededir.
        if (resource.Equals("adapters", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Supervisor;
        }

        // --- Kullanıcı yönetimi: /api/admin/users → tüm yöntemler yalnızca Admin ---
        // (Supervisor 'Ayarlar'ı görür ancak Kullanıcı Yönetimini GÖREMEZ.)
        if (resource.Equals("admin", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Admin;
        }

        // --- Bakım iş emirleri: /api/workorders → en az Operator; silme → Supervisor ---
        // (Viewer gizli/erişimsiz; tüm yöntemler kimlik + Operator gerektirir.)
        if (resource.Equals("workorders", StringComparison.OrdinalIgnoreCase))
        {
            return HttpMethods.IsDelete(method) ? RbacRoleLevel.Supervisor : RbacRoleLevel.Operator;
        }

        // --- Bildirimler: /api/notifications → kimlik doğrulaması yeterli (her rol) ---
        // Viewer seviyesi = "geçerli token gerekir; rol kısıtı yok".
        if (resource.Equals("notifications", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Viewer;
        }

        // --- Kullanıcı dizini / organizasyon şeması: /api/users/* → her rol (geçerli token) ---
        // NOT: Kullanıcı YÖNETİMİ /api/admin/users altındadır (yalnızca Admin).
        if (resource.Equals("users", StringComparison.OrdinalIgnoreCase))
        {
            return RbacRoleLevel.Viewer;
        }

        // Secure-by-default: a newly added state-changing /api endpoint must be
        // explicitly classified above to grant a lower role. This prevents a missed
        // route enumeration from becoming an anonymous side-effecting endpoint.
        if (isMutation)
        {
            return RbacRoleLevel.Supervisor;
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
                        "RBAC reddi: {User} rolü ({Role}) '{Method} {Path}' için yetersiz (gerekli: {Required}).",
                        JwtIdentity.ResolveUser(principal), userLevel, context.Request.Method, path, minLevel);
                    context.Response.StatusCode = 403;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(
                        $"{{\"error\":\"Forbidden: bu işlem için yetersiz rol ({minLevel} gerekli).\"}}");
                    return;
                }
            }

            _logger.LogDebug("JWT doğrulama başarılı. Path: {Path}, User: {User}",
                path, JwtIdentity.ResolveUser(principal));
        }
        catch (SecurityTokenExpiredException)
        {
            // Expired/stale browser tokens are an expected client condition. Keep
            // the diagnostic available without flooding production warning logs.
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: ExpiredToken",
                path);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Token expired.\"}");
            return;
        }
        catch (SecurityTokenException ex)
        {
            // Do not attach the exception: token-validation failures are expected
            // input errors and repeated polling must not emit full stack traces.
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: {Reason}",
                path,
                ex.GetType().Name);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Invalid token.\"}");
            return;
        }
        catch (ArgumentException ex)
        {
            // JwtSecurityTokenHandler reports structurally malformed compact JWTs
            // (wrong segment count/base64 shape) as ArgumentException in some
            // package versions. Treat hostile input as a normal 401, never a 500.
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: {Reason}",
                path,
                ex.GetType().Name);
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("{\"error\":\"Unauthorized: Malformed token.\"}");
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
