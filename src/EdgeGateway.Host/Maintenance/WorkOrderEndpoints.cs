using System.Linq;
using System.Security.Claims;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Maintenance;

/// <summary>
/// Bakım iş emri REST uç noktaları (<c>/api/workorders</c>).
///
/// GÜVENLİK (<see cref="JwtAuthMiddleware"/>):
///   • GET / POST / PUT → en az Operator
///   • DELETE           → en az Supervisor
/// Approve/Reject ayrıca onay motoru yetkisi (IsApprover) gerektirir.
/// </summary>
public static class WorkOrderEndpoints
{
    public static void MapWorkOrderApi(this WebApplication app)
    {
        var wo = app.MapGroup("/api/workorders");
        wo.MapGet("/", GetWorkOrders);
        wo.MapGet("/assignees", GetAssignees);
        wo.MapGet("/approval-settings", GetApprovalSettings);
        wo.MapGet("/{id}", GetWorkOrder);
        wo.MapGet("/{id}/history", GetHistory);
        wo.MapPost("/", CreateWorkOrder);
        wo.MapPut("/{id}", UpdateWorkOrder);
        wo.MapPost("/{id}/approve", ApproveWorkOrder);
        wo.MapPost("/{id}/reject", RejectWorkOrder);
        wo.MapDelete("/{id}", DeleteWorkOrder);
    }

    private static ActorContext Actor(HttpContext ctx)
    {
        var user = ctx.User;
        var username = JwtIdentity.ResolveUser(user);
        var name = user.FindFirst("display_name")?.Value ?? username;
        return new ActorContext(username, name, JwtIdentity.ResolveRole(user));
    }

    private static async Task<IResult> GetWorkOrders(
        WorkOrderService svc, string? status, string? priority, string? assignedTo, CancellationToken ct)
        => Results.Ok(await svc.ListAsync(status, priority, assignedTo, ct));

    private static async Task<IResult> GetWorkOrder(WorkOrderService svc, string id, CancellationToken ct)
    {
        var order = await svc.GetAsync(id, ct);
        return order is null ? Results.NotFound() : Results.Ok(order);
    }

    private static async Task<IResult> GetHistory(WorkOrderService svc, string id, CancellationToken ct)
        => Results.Ok(await svc.GetHistoryAsync(id, ct));

    private static IResult GetApprovalSettings(WorkOrderService svc)
        => Results.Ok(svc.GetApprovalSettings());

    /// <summary>Teknisyen atama açılır listesi için etkin kullanıcılar (Operator+).</summary>
    private static async Task<IResult> GetAssignees(IUserRepository users, CancellationToken ct)
    {
        var list = await users.GetAllAsync(ct);
        return Results.Ok(list
            .Where(u => u.Enabled)
            .Select(u => new AssigneeDto { Username = u.Username, FullName = u.FullName })
            .ToList());
    }

    private static async Task<IResult> CreateWorkOrder(
        HttpContext http, WorkOrderService svc, CreateWorkOrderRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Başlık zorunludur." });
        }

        DateTimeOffset? dueDate = null;
        if (!string.IsNullOrWhiteSpace(request.DueDate))
        {
            if (!DateTimeOffset.TryParse(request.DueDate, out var parsedDueDate))
                return Results.BadRequest(new ErrorResponse { Error = "Geçersiz termin tarihi." });
            dueDate = parsedDueDate;
        }

        var order = new WorkOrder
        {
            Title = request.Title.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Priority = WorkOrderPriorities.IsValid(request.Priority)
                ? request.Priority!
                : WorkOrderPriorities.Medium,
            AssignedToUserId = string.IsNullOrWhiteSpace(request.AssignedToUserId)
                ? null : request.AssignedToUserId.Trim(),
            DueDate = dueDate,
        };

        var created = await svc.CreateAsync(order, Actor(http), ct);
        return Results.Created($"/api/workorders/{created.Id}", created);
    }

    private static async Task<IResult> UpdateWorkOrder(
        HttpContext http, WorkOrderService svc, string id, UpdateWorkOrderRequest request, CancellationToken ct)
    {
        if (request.Priority is not null && !WorkOrderPriorities.IsValid(request.Priority))
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz öncelik." });
        if (request.Status is not null && !WorkOrderStatuses.IsValid(request.Status))
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz durum." });

        var existing = await svc.GetAsync(id, ct);
        if (existing is null) return Results.NotFound();

        // Kapatma (Closed) yalnızca Supervisor+ yetkisiyle yapılabilir; Operator kapatamaz.
        // Frontend Kanban interceptor'ı da bunu yansıtır (anında geri bildirim).
        var actor = Actor(http);
        if (string.Equals(request.Status, WorkOrderStatuses.Closed, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(existing.Status, WorkOrderStatuses.Closed, StringComparison.OrdinalIgnoreCase)
            && !CanClose(actor.Role))
        {
            return Results.Json(
                new ErrorResponse { Error = "Access Denied: Your role cannot transition tickets to Closed." },
                statusCode: 403);
        }

        var patch = new WorkOrder
        {
            Id = id,
            Title = request.Title?.Trim() ?? existing.Title,
            Description = request.Description?.Trim() ?? existing.Description,
            Priority = request.Priority ?? existing.Priority,
            Status = request.Status ?? existing.Status,
            AssignedToUserId = request.AssignedToUserId is null
                ? existing.AssignedToUserId
                : (string.IsNullOrWhiteSpace(request.AssignedToUserId) ? null : request.AssignedToUserId.Trim()),
            ResolutionNotes = request.ResolutionNotes ?? existing.ResolutionNotes,
            DueDate = request.DueDate ?? existing.DueDate,
        };

        var updated = await svc.UpdateAsync(patch, actor, ct);
        return updated is null ? Results.NotFound() : Results.Ok(updated);
    }

    /// <summary>Yalnızca Supervisor ve Admin iş emrini Closed durumuna taşıyabilir.</summary>
    private static bool CanClose(string? role) =>
        string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase)
        || string.Equals(role, "supervisor", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult> ApproveWorkOrder(
        HttpContext http, WorkOrderService svc, string id, ApprovalActionRequest? request, CancellationToken ct)
    {
        var actor = Actor(http);
        if (!svc.IsApprover(actor.Role))
            return Results.Json(new ErrorResponse { Error = "Bu işlem için onay yetkiniz yok." }, statusCode: 403);

        var updated = await svc.ApproveAsync(id, actor, request?.Notes, ct);
        return updated is null ? Results.NotFound() : Results.Ok(updated);
    }

    private static async Task<IResult> RejectWorkOrder(
        HttpContext http, WorkOrderService svc, string id, ApprovalActionRequest? request, CancellationToken ct)
    {
        var actor = Actor(http);
        if (!svc.IsApprover(actor.Role))
            return Results.Json(new ErrorResponse { Error = "Bu işlem için onay yetkiniz yok." }, statusCode: 403);

        var updated = await svc.RejectAsync(id, actor, request?.Notes, ct);
        return updated is null ? Results.NotFound() : Results.Ok(updated);
    }

    private static async Task<IResult> DeleteWorkOrder(WorkOrderService svc, string id, CancellationToken ct)
        => await svc.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound();
}

// ─────────────────────────────────────────── DTO'lar

public sealed class CreateWorkOrderRequest
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Priority { get; set; }
    public string? AssignedToUserId { get; set; }
    public string? DueDate { get; set; }
}

public sealed class UpdateWorkOrderRequest
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Priority { get; set; }
    public string? Status { get; set; }
    public string? AssignedToUserId { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTimeOffset? DueDate { get; set; }
}

public sealed class ApprovalActionRequest
{
    public string? Notes { get; set; }
}

/// <summary>Teknisyen atama listesi öğesi (parola/rol içermez).</summary>
public sealed class AssigneeDto
{
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}
