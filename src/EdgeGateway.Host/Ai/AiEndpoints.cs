using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Ai;

/// <summary>AI düzen üretim uç noktaları.</summary>
public static class AiEndpoints
{
    public static void MapAiApi(this WebApplication app)
    {
        var ai = app.MapGroup("/api/ai");
        ai.MapGet("/status", GetStatus);
        ai.MapPost("/generate-scada", GenerateScada);
        ai.MapPost("/generate-dashboard", GenerateDashboard);
    }

    /// <summary>
    /// AI motorunun durumu — UI, LLM'in yapılandırılıp yapılandırılmadığını
    /// kullanıcıya dürüstçe göstermek için bunu okur.
    /// API anahtarının KENDİSİ asla döndürülmez.
    /// </summary>
    private static IResult GetStatus(AiLayoutGeneratorService service)
    {
        var (configured, model) = service.Status;
        return Results.Ok(new AiStatusResponse
        {
            LlmConfigured = configured,
            Model = configured ? model : null,
            Engine = configured ? "deepseek" : "heuristic",
            Notice = configured
                ? null
                : "DeepSeek API anahtarı tanımlı değil — kural tabanlı düzen motoru kullanılacak.",
        });
    }

    private static Task<IResult> GenerateScada(
        AiLayoutGeneratorService service, AiGenerateRequest? request, CancellationToken ct)
        => GenerateAsync(service, "scada_process", request, ct);

    private static Task<IResult> GenerateDashboard(
        AiLayoutGeneratorService service, AiGenerateRequest? request, CancellationToken ct)
        => GenerateAsync(service, "executive_dashboard", request, ct);

    private static async Task<IResult> GenerateAsync(
        AiLayoutGeneratorService service,
        string layoutType,
        AiGenerateRequest? request,
        CancellationToken ct)
    {
        var req = request ?? new AiGenerateRequest();

        if (!AiFocusModes.IsValid(req.FocusMode))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz focusMode '{req.FocusMode}'. Beklenen: complete | critical | power.",
            });
        }

        if (!AiPageTargets.IsValid(req.PageTarget))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz pageTarget '{req.PageTarget}'. Beklenen: auto | single | multi.",
            });
        }

        var result = await service.GenerateAsync(layoutType, req, ct);
        return Results.Ok(result);
    }
}

/// <summary>AI motor durumu yanıtı.</summary>
public sealed class AiStatusResponse
{
    public bool LlmConfigured { get; set; }

    /// <summary>Yalnızca yapılandırılmışsa model adı; anahtar ASLA dönmez.</summary>
    public string? Model { get; set; }

    public string Engine { get; set; } = "heuristic";
    public string? Notice { get; set; }
}
