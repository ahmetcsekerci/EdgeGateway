using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using System.Text.Json;

namespace EdgeGateway.Host.HighAvailability;

/// <summary>
/// Rejects state-changing API traffic on a passive or not-yet-elected instance.
/// Read-only UI/diagnostic traffic and token issuance remain available.
/// </summary>
public sealed class HaWriteFenceMiddleware
{
    private readonly RequestDelegate _next;

    public HaWriteFenceMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IGatewayLeadership leadership)
    {
        if (IsMutatingApiRequest(context.Request)
            && !context.Request.Path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase)
            && leadership.IsEnabled
            && (!leadership.IsReady || !leadership.IsLeader))
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers["X-EdgeGateway-Role"] = "Passive";
            if (!string.IsNullOrWhiteSpace(leadership.LeaderInstanceId))
            {
                context.Response.Headers["X-EdgeGateway-Leader"] = leadership.LeaderInstanceId;
            }

            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                new ErrorResponse
                {
                    Error = leadership.IsReady
                        ? "This gateway instance is passive; send the request to the active instance."
                        : "Gateway leadership election is not ready; retry after an active instance is elected.",
                },
                EdgeJsonContext.Default.ErrorResponse,
                context.RequestAborted);
            return;
        }

        await _next(context);
    }

    private static bool IsMutatingApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/api")
        && (HttpMethods.IsPost(request.Method)
            || HttpMethods.IsPut(request.Method)
            || HttpMethods.IsPatch(request.Method)
            || HttpMethods.IsDelete(request.Method));
}

public static class HaWriteFenceExtensions
{
    public static IApplicationBuilder UseHaWriteFence(this IApplicationBuilder app) =>
        app.UseMiddleware<HaWriteFenceMiddleware>();
}
