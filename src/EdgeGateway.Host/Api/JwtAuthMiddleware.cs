using System.Security.Claims;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Compatibility shim kept so older deployments/source references continue to compile.
/// Runtime JWT validation and RBAC are handled exclusively by ASP.NET Core's
/// UseAuthentication/UseAuthorization pipeline and ApiAccessRequirement.
/// </summary>
[Obsolete("JWT validation is handled by ASP.NET Core authentication/authorization.")]
public sealed class JwtAuthMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context) => next(context);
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
    /// <summary>No-op compatibility call. Native authentication/authorization already ran.</summary>
    public static IApplicationBuilder UseJwtAuth(this IApplicationBuilder builder) => builder;
}
