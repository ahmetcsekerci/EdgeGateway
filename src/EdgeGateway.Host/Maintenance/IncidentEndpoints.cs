using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Maintenance;

/// <summary>Operational incident API for Alarm -> Incident -> Maintenance traceability.</summary>
public static class IncidentEndpoints
{
    public static void MapIncidentApi(this WebApplication app)
    {
        var incidents = app.MapGroup("/api/incidents");
        incidents.MapGet("/", ListIncidents);
        incidents.MapGet("/{id}", GetIncident);
        incidents.MapPost("/", CreateIncident);
        incidents.MapPost("/from-alarm/{alarmId:long}", CreateFromAlarm);
        incidents.MapPut("/{id}/diagnosis", UpdateDiagnosis);
        incidents.MapPost("/{id}/maintenance", CreateMaintenance);
        incidents.MapPost("/{id}/transition", Transition);
    }

    private static ActorContext Actor(HttpContext ctx)
    {
        var username = JwtIdentity.ResolveUser(ctx.User);
        var name = ctx.User.FindFirst("display_name")?.Value ?? username;
        return new ActorContext(username, name, JwtIdentity.ResolveRole(ctx.User));
    }

    private static async Task<IResult> ListIncidents(
        IncidentService service,
        string? state,
        string? assetId,
        CancellationToken ct)
    {
        IncidentState? parsed = null;
        if (!string.IsNullOrWhiteSpace(state))
        {
            if (!Enum.TryParse<IncidentState>(state, true, out var value))
                return Results.BadRequest(new ErrorResponse { Error = $"Unknown incident state '{state}'." });
            parsed = value;
        }
        return Results.Ok(await service.ListAsync(parsed, assetId, ct));
    }

    private static async Task<IResult> GetIncident(IncidentService service, string id, CancellationToken ct)
    {
        var incident = await service.GetAsync(id, ct);
        return incident is null ? Results.NotFound() : Results.Ok(incident);
    }

    private static async Task<IResult> CreateIncident(
        HttpContext http,
        IncidentService service,
        CreateIncidentRequest request,
        CancellationToken ct)
    {
        try
        {
            var created = await service.CreateManualAsync(
                request.Title ?? string.Empty,
                request.Description,
                request.AssetId,
                request.AlarmIds,
                Actor(http).UserId,
                ct);
            return Results.Created($"/api/incidents/{created.Id}", created);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> CreateFromAlarm(
        HttpContext http,
        IncidentService service,
        IScadaAlarmRepository alarms,
        long alarmId,
        CancellationToken ct)
    {
        var alarm = await alarms.GetEventByIdAsync(alarmId, ct);
        if (alarm is null) return Results.NotFound(new ErrorResponse { Error = $"Alarm event {alarmId} was not found." });
        var incident = await service.GetOrCreateForAlarmAsync(alarm, Actor(http).UserId, ct);
        return Results.Ok(incident);
    }

    private static async Task<IResult> UpdateDiagnosis(
        HttpContext http,
        IncidentService service,
        string id,
        UpdateIncidentDiagnosisRequest request,
        CancellationToken ct)
    {
        try
        {
            var updated = await service.UpdateDiagnosisAsync(
                id, request.RootCause, request.Resolution, request.DowntimeCategory, Actor(http).UserId, ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> CreateMaintenance(
        HttpContext http,
        IncidentService service,
        string id,
        CancellationToken ct)
    {
        try
        {
            var result = await service.CreateMaintenanceForIncidentAsync(id, Actor(http), ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> Transition(
        HttpContext http,
        IncidentService service,
        string id,
        IncidentTransitionRequest request,
        CancellationToken ct)
    {
        if (!Enum.TryParse<IncidentState>(request.State, true, out var next))
            return Results.BadRequest(new ErrorResponse { Error = $"Unknown incident state '{request.State}'." });

        try
        {
            var updated = await service.TransitionAsync(id, next, Actor(http).UserId, request.Reason, ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }
}

public sealed class CreateIncidentRequest
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? AssetId { get; set; }
    public List<long> AlarmIds { get; set; } = [];
}

public sealed class UpdateIncidentDiagnosisRequest
{
    public string? RootCause { get; set; }
    public string? Resolution { get; set; }
    public string? DowntimeCategory { get; set; }
}

public sealed class IncidentTransitionRequest
{
    public string State { get; set; } = string.Empty;
    public string? Reason { get; set; }
}
