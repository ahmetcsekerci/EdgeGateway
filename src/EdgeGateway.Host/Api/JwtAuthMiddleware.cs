using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Compatibility-only implementation retained for legacy unit tests and downstream
/// integrations that instantiate this type directly. The production pipeline does
/// not register this middleware: <see cref="UseJwtAuth"/> is intentionally a no-op,
/// so JwtBearer + ASP.NET Authorization remain the single runtime source of truth.
/// </summary>
[Obsolete("Runtime JWT validation is handled by ASP.NET Core authentication/authorization.")]
public sealed class JwtAuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<JwtAuthMiddleware> _logger;
    private readonly byte[] _key;
    private readonly string _issuer;
    private readonly string _audience;

    public JwtAuthMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<JwtAuthMiddleware> logger)
    {
        _next = next;
        _logger = logger;
        var secret = configuration["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Jwt:Secret must be configured.");
        _key = Encoding.UTF8.GetBytes(secret);
        _issuer = string.IsNullOrWhiteSpace(configuration["Jwt:Issuer"]) ? "EdgeGateway" : configuration["Jwt:Issuer"]!;
        _audience = string.IsNullOrWhiteSpace(configuration["Jwt:Audience"]) ? "EdgeGatewayApi" : configuration["Jwt:Audience"]!;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var minimum = ApiAccessPolicy.MinimumRoleFor(context.Request.Method, context.Request.Path);
        if (minimum is null)
        {
            await _next(context);
            return;
        }

        var header = context.Request.Headers.Authorization.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        try
        {
            var handler = new JwtSecurityTokenHandler();
            handler.InboundClaimTypeMap.Clear();
            var principal = handler.ValidateToken(header["Bearer ".Length..].Trim(), new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(_key),
                ValidateIssuer = true,
                ValidIssuer = _issuer,
                ValidateAudience = true,
                ValidAudience = _audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30)
            }, out _);

            context.User = principal;
            var role = principal.FindFirstValue("role") ?? principal.FindFirstValue(ClaimTypes.Role);
            if (RbacRoles.ToLevel(role) < minimum.Value)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        catch (SecurityTokenExpiredException)
        {
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: ExpiredToken",
                context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        catch (SecurityTokenException ex)
        {
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: {Reason}",
                context.Request.Path,
                ex.GetType().Name);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        catch (ArgumentException ex)
        {
            _logger.LogDebug(
                "JWT validation rejected. Path: {Path}, Reason: {Reason}",
                context.Request.Path,
                ex.GetType().Name);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await _next(context);
    }
}

public static class JwtIdentity
{
    public static string ResolveUser(ClaimsPrincipal? principal)
    {
        if (principal is null) return "unknown";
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

    public static string ResolveRole(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue("role") ?? RbacRoles.Viewer;
}

public static class JwtAuthMiddlewareExtensions
{
    /// <summary>Compatibility call only; native authentication/authorization already ran.</summary>
    public static IApplicationBuilder UseJwtAuth(this IApplicationBuilder builder) => builder;
}
