using System.Security.Claims;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Deployment;

public static class ConfigurationPackageEndpoints
{
    public static void MapConfigurationPackageEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/configuration-packages")
            .RequireAuthorization(RbacPolicies.RequireAdmin);

        group.MapGet("/trust", (ConfigurationPackageService service) =>
            Results.Ok(service.TrustInfo()));

        group.MapPost("/export", Export);
        group.MapPost("/preflight", Preflight);
        group.MapPost("/stage", Stage);
        group.MapGet("/staged", ListStaged);
    }

    private static async Task<IResult> Export(
        ConfigurationPackageService service,
        ConfigurationPackageExportRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.ExportAsync(request, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> Preflight(
        ConfigurationPackageService service,
        ConfigurationPackage package,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.PreflightAsync(package, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> Stage(
        ConfigurationPackageService service,
        ConfigurationPackage package,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = httpContext.User.FindFirstValue("sub")
                ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.User.Identity?.Name
                ?? "unknown";
            var result = await service.StageAsync(package, actor, cancellationToken);
            return result.Staged
                ? Results.Ok(result)
                : Results.Conflict(result);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> ListStaged(
        ConfigurationPackageService service,
        CancellationToken cancellationToken) =>
        Results.Ok((await service.ListStagedAsync(cancellationToken)).ToList());
}
