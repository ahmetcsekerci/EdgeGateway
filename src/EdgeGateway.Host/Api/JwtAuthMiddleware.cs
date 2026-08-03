using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace EdgeGateway.Host.Api;

/// <summary>
/// JWT (HS256) Doğrulama Middleware'i.
/// /api/private/* rotalarını ve /metrics endpoint'ini korur.
/// Token, Authorization: Bearer <token> başlığından alınır.
/// Yapılandırma appsettings.json > "Jwt" bölümünden okunur.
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

        var jwtSection = configuration.GetSection("Jwt");
        _secret = jwtSection.GetValue<string>("Secret") ?? "EdgeGateway-DefaultSecret-ChangeMe!";
        _issuer = jwtSection.GetValue<string>("Issuer") ?? "EdgeGateway";
        _audience = jwtSection.GetValue<string>("Audience") ?? "EdgeGatewayApi";

        _protectedPaths =
        [
            "/api/private",
            "/metrics",
            "/api/admin"
        ];
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        var requiresAuth = _protectedPaths.Any(p => path.StartsWithSegments(p));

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
            _logger.LogDebug("JWT doğrulama başarılı. Path: {Path}, User: {User}",
                path, principal.Identity?.Name ?? "anonymous");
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
/// JwtAuthMiddleware için extension metodu.
/// </summary>
public static class JwtAuthMiddlewareExtensions
{
    public static IApplicationBuilder UseJwtAuth(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<JwtAuthMiddleware>();
    }
}