using System.Security.Claims;
using System.Text.Json;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Host.Api;
using Microsoft.Extensions.Hosting;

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
        group.MapGet("/retirements", (ConfigurationPackageService service) =>
            Results.Ok(service.ListRetirements().ToList()));
        group.MapGet("/apply-plan", GetApplyPlan);
        group.MapPost("/apply-plan", CreateApplyPlan);
        group.MapGet("/activation-status", GetActivationStatus);
        group.MapPost("/apply-plan/queue-activation", QueueActivation);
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
            var actor = ResolveActor(httpContext);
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

    private static async Task<IResult> GetApplyPlan(
        ConfigurationApplyPlanner planner,
        CancellationToken cancellationToken) =>
        Results.Ok(await planner.GetPlanAsync(cancellationToken));

    private static async Task<IResult> CreateApplyPlan(
        ConfigurationApplyPlanner planner,
        ConfigurationApplyPlanRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await planner.PlanAsync(
                request.PackageId,
                ResolveActor(httpContext),
                request.Reason,
                cancellationToken));
        }
        catch (FileNotFoundException ex)
        {
            return Results.NotFound(new ErrorResponse { Error = ex.Message });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException or JsonException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> GetActivationStatus(
        ConfigurationActivationCoordinator activation,
        CancellationToken cancellationToken) =>
        Results.Ok(await activation.GetStatusAsync(cancellationToken));

    private static async Task<IResult> QueueActivation(
        ConfigurationActivationCoordinator activation,
        ConfigurationActivationQueueRequest request,
        HttpContext httpContext,
        IHostApplicationLifetime lifetime,
        CancellationToken cancellationToken)
    {
        try
        {
            var queued = await activation.QueueAsync(
                request.PlanId,
                ResolveActor(httpContext),
                cancellationToken);
            httpContext.Response.OnCompleted(() =>
            {
                lifetime.StopApplication();
                return Task.CompletedTask;
            });
            return Results.Ok(queued);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException or IOException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static string ResolveActor(HttpContext httpContext) =>
        httpContext.User.FindFirstValue("sub")
        ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? httpContext.User.Identity?.Name
        ?? "unknown";
}
