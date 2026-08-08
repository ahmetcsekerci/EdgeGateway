using System.Linq;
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
/// </summary>
public static class WorkOrderEndpoints
{
    public static void MapWorkOrderApi(this WebApplication app)
    {
        var wo = app.MapGroup("/api/workorders");
        wo.MapGet("/", GetWorkOrders);
        wo.MapGet("/assignees", GetAssignees);
        wo.MapGet("/{id}", GetWorkOrder);
        wo.MapPost("/", CreateWorkOrder);
        wo.MapPut("/{id}", UpdateWorkOrder);
        wo.MapDelete("/{id}", DeleteWorkOrder);
    }

    private static async Task<IResult> GetWorkOrders(
        WorkOrderService svc,
        string? status,
        string? priority,
        string? assignedTo,
        CancellationToken ct)
        => Results.Ok(await svc.ListAsync(status, priority, assignedTo, ct));

    private static async Task<IResult> GetWorkOrder(
        WorkOrderService svc, string id, CancellationToken ct)
    {
        var order = await svc.GetAsync(id, ct);
        return order is null ? Results.NotFound() : Results.Ok(order);
    }

    /// <summary>
    /// GET /api/workorders/assignees — teknisyen atama açılır listesi için etkin
    /// kullanıcıların hafif listesi (parola/rol yönetimi ifşa etmeden). Operator+.
    /// </summary>
    private static async Task<IResult> GetAssignees(IUserRepository users, CancellationToken ct)
    {
        var list = await users.GetAllAsync(ct);
        var assignees = list
            .Where(u => u.Enabled)
            .Select(u => new AssigneeDto { Username = u.Username, FullName = u.FullName })
            .ToList();
        return Results.Ok(assignees);
    }

    private static async Task<IResult> CreateWorkOrder(
        WorkOrderService svc, CreateWorkOrderRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Başlık zorunludur." });
        }

        var order = new WorkOrder
        {
            Title = request.Title.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Priority = WorkOrderPriorities.IsValid(request.Priority)
                ? request.Priority!
                : WorkOrderPriorities.Medium,
            Status = WorkOrderStatuses.Open,
            AssignedToUserId = string.IsNullOrWhiteSpace(request.AssignedToUserId)
                ? null
                : request.AssignedToUserId.Trim(),
            DueDate = request.DueDate,
        };

        var created = await svc.CreateAsync(order, ct);
        return Results.Created($"/api/workorders/{created.Id}", created);
    }

    private static async Task<IResult> UpdateWorkOrder(
        WorkOrderService svc, string id, UpdateWorkOrderRequest request, CancellationToken ct)
    {
        if (request.Priority is not null && !WorkOrderPriorities.IsValid(request.Priority))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz öncelik." });
        }
        if (request.Status is not null && !WorkOrderStatuses.IsValid(request.Status))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Geçersiz durum." });
        }

        var existing = await svc.GetAsync(id, ct);
        if (existing is null) return Results.NotFound();

        var updated = await svc.UpdateAsync(new WorkOrder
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
        }, ct);

        return updated is null ? Results.NotFound() : Results.Ok(updated);
    }

    private static async Task<IResult> DeleteWorkOrder(
        WorkOrderService svc, string id, CancellationToken ct)
        => await svc.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound();
}

// ─────────────────────────────────────────── DTO'lar

public sealed class CreateWorkOrderRequest
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string? Priority { get; set; }
    public string? AssignedToUserId { get; set; }
    public DateTimeOffset? DueDate { get; set; }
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

/// <summary>Teknisyen atama listesi öğesi (parola/rol içermez).</summary>
public sealed class AssigneeDto
{
    public string Username { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
}
