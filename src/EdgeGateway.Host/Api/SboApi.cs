using System.Security.Claims;
using EdgeGateway.Host.Sbo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Api;

/// <summary>
/// ISA-101 Select-Before-Operate (SBO) REST API uç noktaları.
/// Kritik kontrol komutları için iki aşamalı onay yaşam döngüsü.
/// </summary>
public static class SboApi
{
    public static void MapSboApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/sbo").RequireAuthorization("operator");

        // POST /api/sbo/select — Operatör bir etiket ve hedef değer seçer
        group.MapPost("/select", async (
            [FromBody] SboSelectRequest request,
            HttpContext context,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "operator";
            var userName = context.User.FindFirstValue("full_name") ?? userId;
            var sessionId = context.Connection.Id ?? Guid.NewGuid().ToString("N");

            if (string.IsNullOrWhiteSpace(request.TagId))
            {
                return Results.BadRequest(new { error = "TagId zorunludur." });
            }

            var session = await sboService.SelectAsync(
                request.TagId,
                request.TargetValue,
                userId,
                userName,
                sessionId,
                request.TimeoutSeconds > 0 ? request.TimeoutSeconds : 30,
                ct);

            return Results.Ok(new
            {
                sbo_id = session.Id,
                tag_id = session.TagId,
                target_value = session.TargetValue,
                state = session.State,
                expires_at = session.ExpiresAt,
                message = $"SBO seçildi. Onaylamak için id: {session.Id}"
            });
        });

        // POST /api/sbo/confirm — Denetçi/amir SBO'yu onaylar
        group.MapPost("/confirm", async (
            [FromBody] SboConfirmRequest request,
            HttpContext context,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "supervisor";

            if (string.IsNullOrWhiteSpace(request.SboId))
            {
                return Results.BadRequest(new { error = "sbo_id zorunludur." });
            }

            var ok = await sboService.ConfirmAsync(request.SboId, userId, ct);
            return ok
                ? Results.Ok(new { sbo_id = request.SboId, state = "Approved", message = "SBO onaylandı." })
                : Results.Problem("Onay başarısız: oturum bulunamadı, zaten işlendi veya süresi doldu.", statusCode: 410);
        });

        // POST /api/sbo/execute — Onaylanmış SBO'yu yürütür
        group.MapPost("/execute", async (
            [FromBody] SboExecuteRequest request,
            HttpContext context,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "operator";

            if (string.IsNullOrWhiteSpace(request.SboId))
            {
                return Results.BadRequest(new { error = "sbo_id zorunludur." });
            }

            var ok = await sboService.ExecuteAsync(request.SboId, userId, ct);
            return ok
                ? Results.Ok(new { sbo_id = request.SboId, state = "Executed", message = "SBO yürütüldü." })
                : Results.Problem("Yürütme başarısız: oturum bulunamadı, onaylanmadı veya süresi doldu.", statusCode: 410);
        });

        // POST /api/sbo/cancel — Bekleyen/onaylanmış SBO'yu iptal eder
        group.MapPost("/cancel", async (
            [FromBody] SboCancelRequest request,
            HttpContext context,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "operator";

            if (string.IsNullOrWhiteSpace(request.SboId))
            {
                return Results.BadRequest(new { error = "sbo_id zorunludur." });
            }

            var ok = await sboService.CancelAsync(request.SboId, userId, request.Reason, ct);
            return ok
                ? Results.Ok(new { sbo_id = request.SboId, state = "Cancelled", message = "SBO iptal edildi." })
                : Results.Problem("İptal başarısız: oturum bulunamadı veya zaten işlendi.", statusCode: 410);
        });

        // GET /api/sbo/recent — Son N SBO denetim kaydı (tüm durumlar)
        group.MapGet("/recent", async (
            [FromQuery] int limit,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            if (limit <= 0 || limit > 500)
            {
                limit = 100;
            }

            var records = await sboService.GetRecentAsync(limit, ct);
            return Results.Ok(records);
        });

        // GET /api/sbo/active — Aktif SBO oturumları (Pending/Approved)
        group.MapGet("/active", async (
            HttpContext context,
            SboAuditService sboService,
            CancellationToken ct) =>
        {
            var sessionId = context.Connection.Id ?? string.Empty;
            var records = await sboService.GetActiveBySessionAsync(sessionId, ct);
            return Results.Ok(records);
        });
    }
}

// --- İstek / Yanıt modelleri ---

public sealed class SboSelectRequest
{
    public string? TagId { get; set; }
    public double TargetValue { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
}

public sealed class SboConfirmRequest
{
    public string? SboId { get; set; }
}

public sealed class SboExecuteRequest
{
    public string? SboId { get; set; }
}

public sealed class SboCancelRequest
{
    public string? SboId { get; set; }
    public string? Reason { get; set; }
}