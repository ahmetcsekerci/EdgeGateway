using System.Security.Claims;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Migration;

public sealed class CreateCutoverRequest
{
    public string ResponsibleEngineer { get; set; } = string.Empty;
    public string ChangeTicket { get; set; } = string.Empty;
    public DateTimeOffset PlannedWindowStartUtc { get; set; }
    public DateTimeOffset PlannedWindowEndUtc { get; set; }
    public string ExternalAuthorityTransferProcedure { get; set; } = string.Empty;
    public string RollbackPlan { get; set; } = string.Empty;
}

public sealed class CutoverChecklistUpdateRequest
{
    public bool Completed { get; set; }
    public string? Note { get; set; }
}

public sealed class CutoverNoteRequest
{
    public string Note { get; set; } = string.Empty;
}

public sealed class CutoverReasonRequest
{
    public string Reason { get; set; } = string.Empty;
}

public static class CutoverEndpoints
{
    public static void MapCutoverApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/migrations/{projectId}/cutover")
            .RequireAuthorization(RbacPolicies.RequireSupervisor);

        group.MapGet("/", GetLatest);
        group.MapGet("/events", GetEvents);
        group.MapPost("/", Create);
        group.MapPost("/qualify", Qualify);
        group.MapPut("/checklist/{itemId}", UpdateChecklist);
        group.MapPost("/ready", Ready);
        group.MapPost("/approve", Approve).RequireAuthorization(RbacPolicies.RequireAdmin);
        group.MapPost("/start", Start);
        group.MapPost("/confirm-authority-transfer", ConfirmAuthorityTransfer);
        group.MapPost("/accept", Accept).RequireAuthorization(RbacPolicies.RequireAdmin);
        group.MapPost("/rollback", Rollback);
        group.MapPost("/cancel", Cancel).RequireAuthorization(RbacPolicies.RequireAdmin);
    }

    private static async Task<IResult> GetLatest(
        string projectId,
        CutoverOrchestrator service,
        CancellationToken ct)
    {
        try
        {
            return Results.Ok(await service.GetLatestAsync(projectId, ct));
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> GetEvents(
        string projectId,
        CutoverOrchestrator service,
        CancellationToken ct)
    {
        try
        {
            return Results.Ok((await service.GetEventsAsync(projectId, ct)).ToList());
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> Create(
        string projectId,
        CreateCutoverRequest request,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.CreateAsync(
            projectId,
            request.ResponsibleEngineer,
            request.ChangeTicket,
            request.PlannedWindowStartUtc,
            request.PlannedWindowEndUtc,
            request.ExternalAuthorityTransferProcedure,
            request.RollbackPlan,
            Actor(http),
            ct));

    private static async Task<IResult> Qualify(
        string projectId,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.QualifyShadowAsync(projectId, Actor(http), ct));

    private static async Task<IResult> UpdateChecklist(
        string projectId,
        string itemId,
        CutoverChecklistUpdateRequest request,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.SetChecklistAsync(
            projectId,
            itemId,
            request.Completed,
            request.Note,
            Actor(http),
            ct));

    private static async Task<IResult> Ready(
        string projectId,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.MarkReadyForApprovalAsync(projectId, Actor(http), ct));

    private static async Task<IResult> Approve(
        string projectId,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.ApproveAsync(projectId, Actor(http), ct));

    private static async Task<IResult> Start(
        string projectId,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.StartAsync(projectId, Actor(http), ct));

    private static async Task<IResult> ConfirmAuthorityTransfer(
        string projectId,
        CutoverNoteRequest request,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.ConfirmExternalAuthorityTransferAsync(
            projectId,
            request.Note,
            Actor(http),
            ct));

    private static async Task<IResult> Accept(
        string projectId,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.AcceptAsync(projectId, Actor(http), ct));

    private static async Task<IResult> Rollback(
        string projectId,
        CutoverReasonRequest request,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.RollbackAsync(projectId, request.Reason, Actor(http), ct));

    private static async Task<IResult> Cancel(
        string projectId,
        CutoverReasonRequest request,
        CutoverOrchestrator service,
        HttpContext http,
        CancellationToken ct) =>
        await Execute(() => service.CancelAsync(projectId, request.Reason, Actor(http), ct));

    private static async Task<IResult> Execute(Func<Task<CutoverPlan>> action)
    {
        try
        {
            return Results.Ok(await action());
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
[JsonSerializable(typeof(CreateCutoverRequest))]
[JsonSerializable(typeof(CutoverChecklistUpdateRequest))]
[JsonSerializable(typeof(CutoverNoteRequest))]
[JsonSerializable(typeof(CutoverReasonRequest))]
[JsonSerializable(typeof(CutoverPlan))]
[JsonSerializable(typeof(CutoverChecklistItem))]
[JsonSerializable(typeof(List<CutoverChecklistItem>))]
[JsonSerializable(typeof(CutoverEvidenceSnapshot))]
[JsonSerializable(typeof(CutoverEvent))]
[JsonSerializable(typeof(List<CutoverEvent>))]
internal sealed partial class CutoverApiJsonContext : JsonSerializerContext;
