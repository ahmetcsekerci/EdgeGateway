using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Api;

/// <summary>
/// HTTP security headers middleware.
/// Adds HSTS, Content-Security-Policy, X-Frame-Options, X-Content-Type-Options,
/// Referrer-Policy, and Permissions-Policy headers to every response.
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;

        // HSTS: enforce HTTPS for 1 year (only over HTTPS to avoid breaking HTTP dev)
        if (context.Request.IsHttps)
        {
            headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        }

        // Prevent MIME-type sniffing
        headers["X-Content-Type-Options"] = "nosniff";

        // Prevent clickjacking
        headers["X-Frame-Options"] = "DENY";

        // Referrer policy: send full referrer only for same-origin
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        // Permissions policy: disable camera, microphone, geolocation by default
        headers["Permissions-Policy"] =
            "camera=(), microphone=(), geolocation=(), interest-cohort=()";

        // Content-Security-Policy: strict but allows the SPA to function.
        // connect-src 'self' ws: wss: -- needed for SignalR WebSocket.
        // style-src 'unsafe-inline' -- needed for Tailwind / inline styles in the designer.
        // script-src 'self' -- blocks inline scripts; add 'unsafe-inline' only if the
        //   designer or AI preview widget requires it.
        headers["Content-Security-Policy"] =
            "default-src 'self'; " +
            "connect-src 'self' ws: wss:; " +
            "style-src 'self' 'unsafe-inline'; " +
            "script-src 'self'; " +
            "img-src 'self' data: blob:; " +
            "font-src 'self'; " +
            "frame-ancestors 'none'; " +
            "base-uri 'self'; " +
            "form-action 'self';";

        // Remove server header to avoid leaking runtime version
        headers.Remove("Server");
        headers["Server"] = "EdgeGateway";

        await _next(context);
    }
}

/// <summary>Extension method to register SecurityHeadersMiddleware.</summary>
public static class SecurityHeadersMiddlewareExtensions
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder builder)
    {
        return builder.UseMiddleware<SecurityHeadersMiddleware>();
    }
}