using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Notifications;

/// <summary>
/// Uygulama-içi bildirim uç noktaları (<c>/api/notifications</c>). Her kullanıcı
/// yalnızca kendi bildirimlerini görür/onaylar. <see cref="JwtAuthMiddleware"/>
/// tarafından kimlik doğrulaması zorunlu kılınır (herhangi bir rol).
/// </summary>
public static class NotificationEndpoints
{
    public static void MapNotificationApi(this WebApplication app)
    {
        var n = app.MapGroup("/api/notifications");
        n.MapGet("/", GetNotifications);
        n.MapGet("/unread-count", GetUnreadCount);
        n.MapPost("/{id}/ack", Acknowledge);
        n.MapPost("/ack-all", AcknowledgeAll);
    }

    private static async Task<IResult> GetNotifications(
        HttpContext http, INotificationRepository repo, int? limit, CancellationToken ct)
    {
        var user = JwtIdentity.ResolveUser(http.User);
        return Results.Ok(await repo.GetForUserAsync(user, limit ?? 50, ct));
    }

    private static async Task<IResult> GetUnreadCount(
        HttpContext http, INotificationRepository repo, CancellationToken ct)
    {
        var user = JwtIdentity.ResolveUser(http.User);
        var count = await repo.CountUnreadAsync(user, ct);
        return Results.Ok(new UnreadCountDto { Count = count });
    }

    private static async Task<IResult> Acknowledge(
        HttpContext http, INotificationRepository repo, string id, CancellationToken ct)
    {
        var user = JwtIdentity.ResolveUser(http.User);
        return await repo.AcknowledgeAsync(id, user, ct)
            ? Results.Ok(new MessageResponse { Message = "acknowledged" })
            : Results.NotFound();
    }

    private static async Task<IResult> AcknowledgeAll(
        HttpContext http, INotificationRepository repo, CancellationToken ct)
    {
        var user = JwtIdentity.ResolveUser(http.User);
        var count = await repo.AcknowledgeAllAsync(user, ct);
        return Results.Ok(new UnreadCountDto { Count = count });
    }
}

public sealed class UnreadCountDto
{
    public int Count { get; set; }
}
