using System.Security.Claims;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Migration;

public sealed class CreateCommissioningProjectRequest
{
    public string Name { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string MigrationProjectId { get; set; } = string.Empty;
    public string ResponsibleEngineer { get; set; } = string.Empty;
    public string ChangeTicket { get; set; } = string.Empty;
}

public sealed class CommissioningChecklistUpdateRequest
{
    public bool Completed { get; set; }
    public string? Note { get; set; }
}

public sealed class CommissioningCancelRequest
{
    public string Reason { get; set; } = string.Empty;
}

public static class CommissioningEndpoints
{
    public static void MapCommissioningApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/commissioning/projects")
            .RequireAuthorization(RbacPolicies.RequireSupervisor);

        group.MapGet("/", async (CommissioningOrchestrator service, CancellationToken ct) =>
            Results.Ok((await service.ListAsync(ct)).ToList()));

        group.MapGet("/{id}", Get);
        group.MapGet("/{id}/events", Events);
        group.MapGet("/{id}/readiness", Readiness);
        group.MapPost("/", Create);
        group.MapPut("/{id}/checklist/{itemId}", Checklist);
        group.MapPost("/{id}/refresh-state", RefreshState);
        group.MapPost("/{id}/cancel", Cancel).RequireAuthorization(RbacPolicies.RequireAdmin);
    }

    private static async Task<IResult> Get(
        string id,
        CommissioningOrchestrator service,
        CancellationToken ct)
    {
        var project = await service.GetAsync(id, ct);
        return project is null
            ? Results.NotFound(new ErrorResponse { Error = $"Commissioning project '{id}' was not found." })
            : Results.Ok(project);
    }

    private static async Task<IResult> Events(
        string id,
        CommissioningOrchestrator service,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok((await service.EventsAsync(id, ct)).ToList()));

    private static async Task<IResult> Readiness(
        string id,
        CommissioningOrchestrator service,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok(await service.EvaluateAsync(id, ct)));

    private static async Task<IResult> Create(
        CreateCommissioningProjectRequest request,
        CommissioningOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok(await service.CreateAsync(
            request.Name,
            request.SiteId,
            request.MigrationProjectId,
            request.ResponsibleEngineer,
            request.ChangeTicket,
            Actor(http),
            ct)));

    private static async Task<IResult> Checklist(
        string id,
        string itemId,
        CommissioningChecklistUpdateRequest request,
        CommissioningOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok(await service.SetChecklistAsync(
            id,
            itemId,
            request.Completed,
            request.Note,
            Actor(http),
            ct)));

    private static async Task<IResult> RefreshState(
        string id,
        CommissioningOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok(await service.RefreshStateAsync(id, Actor(http), ct)));

    private static async Task<IResult> Cancel(
        string id,
        CommissioningCancelRequest request,
        CommissioningOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(async () => Results.Ok(await service.CancelAsync(id, request.Reason, Actor(http), ct)));

    private static async Task<IResult> Execute(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new ErrorResponse { Error = ex.Message });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InvalidDataException)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static string Actor(HttpContext http) =>
        http.User.FindFirstValue("sub")
        ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? http.User.Identity?.Name
        ?? "unknown";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CreateCommissioningProjectRequest))]
[JsonSerializable(typeof(CommissioningChecklistUpdateRequest))]
[JsonSerializable(typeof(CommissioningCancelRequest))]
[JsonSerializable(typeof(CommissioningProject))]
[JsonSerializable(typeof(List<CommissioningProject>))]
[JsonSerializable(typeof(CommissioningChecklistItem))]
[JsonSerializable(typeof(List<CommissioningChecklistItem>))]
[JsonSerializable(typeof(CommissioningReadinessGate))]
[JsonSerializable(typeof(List<CommissioningReadinessGate>))]
[JsonSerializable(typeof(CommissioningReadinessReport))]
[JsonSerializable(typeof(CommissioningEvent))]
[JsonSerializable(typeof(List<CommissioningEvent>))]
internal sealed partial class CommissioningApiJsonContext : JsonSerializerContext;
