namespace EdgeGateway.Host.Api;

/// <summary>
/// Prevents production management/API traffic from silently crossing a plaintext
/// ingress. Liveness/readiness remain available on the isolated container network.
/// </summary>
public sealed class HttpsEnforcementMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var required = configuration.GetValue<bool>("Ingress:RequireHttps");
        var healthProbe = context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
        if (required && !healthProbe && !context.Request.IsHttps)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            context.Response.Headers.Upgrade = "TLS/1.2, HTTP/1.1";
            await context.Response.WriteAsJsonAsync(new
            {
                error = "HTTPS is required for production management traffic."
            });
            return;
        }

        await next(context);
    }
}

public static class HttpsEnforcementMiddlewareExtensions
{
    public static IApplicationBuilder UseProductionHttpsEnforcement(this IApplicationBuilder app) =>
        app.UseMiddleware<HttpsEnforcementMiddleware>();
}
