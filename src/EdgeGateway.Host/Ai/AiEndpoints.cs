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

        // Phase 5 — AI Operations
        ai.MapPost("/anomaly/score", ScoreAnomaly);
        ai.MapGet("/anomaly/stats/{tagId}", GetAnomalyStats);
        ai.MapPost("/anomaly/analyze", AnalyzeAnomaly);
        ai.MapPost("/query", NaturalLanguageQuery);
        ai.MapPost("/alarm-rationalization", AlarmRationalization);
    }

    /// <summary>
    /// AI motorunun durumu — UI, LLM'in yapılandırılıp yapılandırılmadığını
    /// kullanıcıya dürüstçe göstermek için bunu okur. API anahtarının KENDİSİ
    /// asla döndürülmez. Execution policy de açıkça yayınlanır: AI advisory-only.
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

    // ──────────────────────────────────────────
    // Phase 5.1 — Anomaly Detection
    // ──────────────────────────────────────────

    private static IResult ScoreAnomaly(
        AiAnomalyDetector detector,
        AnomalyScoreRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.TagId))
            return Results.BadRequest(new ErrorResponse { Error = "TagId is required." });

        var result = detector.Score(request.TagId, request.Value, request.Timestamp ?? DateTimeOffset.UtcNow);
        return Results.Ok(result);
    }

    private static IResult GetAnomalyStats(
        AiAnomalyDetector detector,
        string tagId)
    {
        var stats = detector.GetStats(tagId);
        if (stats is null)
            return Results.NotFound(new ErrorResponse { Error = $"No statistics available for tag '{tagId}'." });

        return Results.Ok(stats);
    }

    private static async Task<IResult> AnalyzeAnomaly(
        AiAnomalyDetector detector,
        DeepSeekClient deepSeek,
        AnomalyAnalyzeRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TagId))
            return Results.BadRequest(new ErrorResponse { Error = "TagId is required." });

        var analysis = await detector.AnalyzeHistoryAsync(request.TagId, request.Limit ?? 100, ct);

        if (deepSeek.IsConfigured && analysis.SampleCount >= 2)
        {
            try
            {
                const string sys =
                    "You are an industrial reliability analyst. In 2-3 concise sentences, explain the " +
                    "statistical anomaly finding for a plant operator. Be specific and actionable. Plain text, no markdown.";
                var user =
                    $"Tag '{analysis.TagId}': {analysis.SampleCount} samples, mean={analysis.Mean}, " +
                    $"stdDev={analysis.StdDev}, range [{analysis.Min}, {analysis.Max}], " +
                    $"{analysis.AnomalyCount} anomalies and {analysis.WarningCount} warnings flagged (|Z|>=3 = anomaly).";
                var llm = await deepSeek.SummarizeAsync(sys, user, ct);
                if (llm.Success && !string.IsNullOrWhiteSpace(llm.Content))
                {
                    analysis.Explanation = llm.Content.Trim();
                    analysis.Engine = "deepseek";
                }
            }
            catch
            {
                // Keep the deterministic heuristic explanation on any LLM failure.
            }
        }

        return Results.Ok(analysis);
    }

    // ──────────────────────────────────────────
    // Phase 5.2 — Natural Language Tag Query
    // ──────────────────────────────────────────

    private static async Task<IResult> NaturalLanguageQuery(
        AiNaturalLanguageQueryService queryService,
        NaturalLanguageQueryRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
            return Results.BadRequest(new ErrorResponse { Error = "Question is required." });

        var result = await queryService.ExecuteAsync(request.Question, ct);
        return Results.Ok(result);
    }

    // ──────────────────────────────────────────
    // Phase 5.3 — AI Alarm Rationalization
    // ──────────────────────────────────────────

    private static async Task<IResult> AlarmRationalization(
        AiAlarmRationalizationService rationalizationService,
        AlarmRationalizationRequest request,
        CancellationToken ct)
    {
        var result = await rationalizationService.AnalyzeRecentAsync(request.WindowMinutes, ct);
        return Results.Ok(result);
    }
}

/// <summary>AI motor durumu yanıtı.</summary>
public sealed class AiStatusResponse
{
    public bool LlmConfigured { get; set; }
    public string? Model { get; set; }
    public string Engine { get; set; } = "heuristic";
    public string? Notice { get; set; }

    /// <summary>AI can analyze/recommend only; it cannot execute control actions.</summary>
    public string ExecutionMode { get; set; } = AiExecutionSafetyPolicy.ExecutionMode;
    public bool DirectExecutionAllowed { get; set; }
    public bool HumanApprovalRequired { get; set; } = true;
    public string HumanControlFlow { get; set; } = AiExecutionSafetyPolicy.HumanControlFlow;
}

public sealed class AnomalyScoreRequest
{
    public string TagId { get; set; } = string.Empty;
    public double Value { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
}

public sealed class NaturalLanguageQueryRequest
{
    public string Question { get; set; } = string.Empty;
}

public sealed class AlarmRationalizationRequest
{
    public int WindowMinutes { get; set; } = 15;
}

public sealed class AnomalyAnalyzeRequest
{
    public string TagId { get; set; } = string.Empty;
    public int? Limit { get; set; }
}
