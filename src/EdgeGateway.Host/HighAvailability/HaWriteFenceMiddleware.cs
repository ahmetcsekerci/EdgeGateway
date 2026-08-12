using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Ai;
using EdgeGateway.Host.Api;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.HighAvailability;

/// <summary>
/// Rejects unsafe state-changing traffic. AI endpoints are permanently advisory-only;
/// ordinary mutating API traffic additionally requires the shared HA coordinator to
/// confirm this exact instance/epoch as the unexpired leader.
/// </summary>
public sealed class HaWriteFenceMiddleware
{
    private readonly RequestDelegate _next;

    public HaWriteFenceMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IGatewayLeadership leadership,
        IOptions<HaOptions> options)
    {
        // P10 safety invariant: an LLM/AI route can analyze and recommend, but it
        // cannot become an actuator endpoint by accident. Human operators must leave
        // /api/ai and use the normal JWT + SBO + HA-fenced control path.
        if (AiExecutionSafetyPolicy.IsDirectExecutionAttempt(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.Headers["X-EdgeGateway-AI-Execution-Mode"] = AiExecutionSafetyPolicy.ExecutionMode;

            await JsonSerializer.SerializeAsync(
                context.Response.Body,
                new ErrorResponse
                {
                    Error = "AI endpoints are advisory-only. Operational execution requires an authenticated human operator using the standard Select-Before-Operate control flow.",
                },
                EdgeJsonContext.Default.ErrorResponse,
                context.RequestAborted);
            return;
        }

        if (IsMutatingApiRequest(context.Request)
            && !context.Request.Path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase)
            && leadership.IsEnabled)
        {
            var fence = await HaLeaseFence.ValidateAsync(
                leadership,
                options.Value,
                context.RequestAborted);

            if (!fence.IsValid)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                context.Response.ContentType = "application/json; charset=utf-8";
                context.Response.Headers["X-EdgeGateway-Role"] = "Fenced";
                context.Response.Headers["X-EdgeGateway-Epoch"] = fence.Epoch.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(fence.LeaderInstanceId))
                {
                    context.Response.Headers["X-EdgeGateway-Leader"] = fence.LeaderInstanceId;
                }

                await JsonSerializer.SerializeAsync(
                    context.Response.Body,
                    new ErrorResponse
                    {
                        Error = $"HA write fence rejected this operation ({fence.Reason}). Retry through the current active instance.",
                    },
                    EdgeJsonContext.Default.ErrorResponse,
                    context.RequestAborted);
                return;
            }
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
