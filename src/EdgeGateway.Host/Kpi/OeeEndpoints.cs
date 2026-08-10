using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Kpi;

public static class OeeEndpoints
{
    public static void MapOeeEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/oee").RequireAuthorization();
        group.MapGet("/dashboard", GetDashboard);
    }

    private static async Task<IResult> GetDashboard(
        IOeeEngine engine,
        double? windowHours,
        double? shiftHours,
        CancellationToken ct)
    {
        var window = windowHours ?? 24;
        var shift = shiftHours ?? 8;
        if (!double.IsFinite(window) || window is < 1 or > 24 * 31)
        {
            return Results.BadRequest(new ErrorResponse { Error = "windowHours 1 ile 744 arasında olmalıdır." });
        }

        if (!double.IsFinite(shift) || shift is < 1 or > 24 || shift > window)
        {
            return Results.BadRequest(new ErrorResponse { Error = "shiftHours 1 ile 24 arasında ve pencereden kısa olmalıdır." });
        }

        if (Math.Ceiling(window / shift) > 31)
        {
            return Results.BadRequest(new ErrorResponse { Error = "En fazla 31 vardiya dilimi istenebilir." });
        }

        return Results.Ok(await engine.GetDashboardAsync(window, shift, ct));
    }
}
