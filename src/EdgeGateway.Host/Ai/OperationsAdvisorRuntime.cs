using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Intelligence;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Http.Json;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Collects bounded persisted evidence and delegates interpretation to an advisory-only
/// provider. It has no dependency on control/write services and therefore cannot execute
/// any operational action suggested by a model.
/// </summary>
public sealed class OperationsAdvisorService(
    IIncidentRepository incidents,
    IScadaAlarmRepository alarms,
    IOperationsAdvisoryProvider provider,
    TimeProvider timeProvider)
{
    public async Task<OperationsInvestigationResult> InvestigateAsync(
        OperationsInvestigationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var end = request.To ?? timeProvider.GetUtcNow();
        var start = request.From ?? end.AddHours(-24);
        var evidence = await CollectEvidenceAsync(start, end, request.AssetId, cancellationToken);
        var context = InvestigationContextPolicy.Create(
            request.Question ?? string.Empty,
            evidence,
            start,
            end,
            request.MaximumEvidence ?? 500);

        AdvisoryResponse advisory;
        try
        {
            advisory = await provider.InvestigateAsync(context, cancellationToken);
        }
        catch
        {
            advisory = await new UnavailableOperationsAdvisoryProvider()
                .InvestigateAsync(context, cancellationToken);
        }

        return new OperationsInvestigationResult(context, EnsureHumanReview(advisory));
    }

    private async Task<List<EvidenceReference>> CollectEvidenceAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        string? assetId,
        CancellationToken cancellationToken)
    {
        var normalizedAsset = string.IsNullOrWhiteSpace(assetId) ? null : assetId.Trim();
        var incidentTask = incidents.GetAllAsync(assetId: normalizedAsset, ct: cancellationToken);
        var alarmTask = alarms.GetEventHistoryAsync(limit: 1_500, ct: cancellationToken);
        await Task.WhenAll(incidentTask, alarmTask);

        var evidence = new List<EvidenceReference>();
        foreach (var incident in incidentTask.Result)
        {
            if (incident.CreatedAt < from || incident.CreatedAt >= to) continue;
            evidence.Add(new EvidenceReference(
                $"incident:{incident.Id}",
                "incident",
                incident.CreatedAt,
                IncidentSummary(incident),
                $"/api/incidents/{Uri.EscapeDataString(incident.Id)}"));
        }

        foreach (var alarm in alarmTask.Result)
        {
            if (alarm.TriggeredAt < from || alarm.TriggeredAt >= to) continue;
            if (normalizedAsset is not null &&
                !string.Equals(alarm.AssetIdSnapshot, normalizedAsset, StringComparison.Ordinal))
                continue;

            evidence.Add(new EvidenceReference(
                $"alarm:{alarm.Id}",
                "alarm",
                alarm.TriggeredAt,
                AlarmSummary(alarm),
                "/api/alarms"));
        }

        return evidence;
    }

    private static string IncidentSummary(Incident incident)
    {
        var builder = new StringBuilder();
        builder.Append("Incident '").Append(Safe(incident.Title, 140)).Append("' state=").Append(incident.State);
        if (!string.IsNullOrWhiteSpace(incident.AssetId)) builder.Append(" asset=").Append(Safe(incident.AssetId, 100));
        if (!string.IsNullOrWhiteSpace(incident.RootCause)) builder.Append(" rootCause=").Append(Safe(incident.RootCause, 180));
        if (!string.IsNullOrWhiteSpace(incident.DowntimeCategory)) builder.Append(" downtimeCategory=").Append(Safe(incident.DowntimeCategory, 100));
        if (incident.ResolvedAt.HasValue)
            builder.Append(" resolutionMinutes=")
                .Append((incident.ResolvedAt.Value - incident.CreatedAt).TotalMinutes.ToString("F1", CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    private static string AlarmSummary(ScadaAlarmEvent alarm)
    {
        var builder = new StringBuilder();
        builder.Append("Alarm '").Append(Safe(alarm.RuleName, 140)).Append("' severity=").Append(Safe(alarm.Severity, 30))
            .Append(" state=").Append(Safe(alarm.State, 40));
        if (!string.IsNullOrWhiteSpace(alarm.AssetIdSnapshot)) builder.Append(" asset=").Append(Safe(alarm.AssetIdSnapshot, 100));
        if (!string.IsNullOrWhiteSpace(alarm.TagId)) builder.Append(" tag=").Append(Safe(alarm.TagId, 120));
        builder.Append(" value=").Append(alarm.ValueAtTrigger.ToString("G8", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(alarm.MessageSnapshot)) builder.Append(" message=").Append(Safe(alarm.MessageSnapshot, 200));
        return builder.ToString();
    }

    private static AdvisoryResponse EnsureHumanReview(AdvisoryResponse response)
    {
        var review = response.HumanReviewRequired
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => Safe(item, 500))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        const string mandatory = "A human must review evidence and authorize every operational action.";
        if (!review.Contains(mandatory, StringComparer.Ordinal)) review.Add(mandatory);
        return response with
        {
            Confidence = Math.Clamp(response.Confidence, 0m, 1m),
            HumanReviewRequired = review,
        };
    }

    internal static string Safe(string? value, int maxLength)
    {
        var normalized = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }
}

/// <summary>
/// DeepSeek-backed interpretation with strict output validation. Model-supplied
/// citations are accepted only when they reference evidence already present in the
/// bounded investigation context. Any provider/JSON failure returns the safe fallback.
/// </summary>
public sealed class DeepSeekOperationsAdvisoryProvider(DeepSeekClient client) : IOperationsAdvisoryProvider
{
    public async Task<AdvisoryResponse> InvestigateAsync(
        InvestigationContext context,
        CancellationToken cancellationToken = default)
    {
        if (!client.IsConfigured)
            return await Fallback(context, cancellationToken);

        var result = await client.AnalyzeAlarmsAsync(
            BuildEvidencePrompt(context),
            SystemPrompt,
            cancellationToken);
        if (!result.Success || string.IsNullOrWhiteSpace(result.Content))
            return await Fallback(context, cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(result.Content);
            var root = document.RootElement;
            var observed = ReadStrings(root, "observedFacts", 20);
            var hypotheses = ReadStrings(root, "hypotheses", 12);
            var review = ReadStrings(root, "humanReviewRequired", 12).ToList();
            var citationIds = ReadStrings(root, "citationIds", 50).ToHashSet(StringComparer.Ordinal);
            var allowed = context.Evidence.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var citations = citationIds.Where(allowed.ContainsKey).Select(id => allowed[id]).ToList();
            decimal confidence = 0;
            if (root.TryGetProperty("confidence", out var confidenceNode) && confidenceNode.TryGetDecimal(out var parsed))
                confidence = Math.Clamp(parsed, 0m, 1m);

            if (hypotheses.Count > 0 && citations.Count == 0)
                review.Add("Provider returned hypotheses without valid evidence citations; treat them as unsubstantiated.");

            return new AdvisoryResponse(observed, hypotheses, citations, confidence, review);
        }
        catch (JsonException)
        {
            return await Fallback(context, cancellationToken);
        }
    }

    private static Task<AdvisoryResponse> Fallback(InvestigationContext context, CancellationToken cancellationToken) =>
        new UnavailableOperationsAdvisoryProvider().InvestigateAsync(context, cancellationToken);

    private static IReadOnlyList<string> ReadStrings(JsonElement root, string property, int maxItems)
    {
        if (!root.TryGetProperty(property, out var node) || node.ValueKind != JsonValueKind.Array) return [];
        return node.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => OperationsAdvisorService.Safe(item.GetString(), 500))
            .Where(item => item.Length > 0)
            .Take(maxItems)
            .ToList();
    }

    private static string BuildEvidencePrompt(InvestigationContext context)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"Question: {OperationsAdvisorService.Safe(context.Question, 500)}");
        builder.AppendLine($"Window: {context.WindowStart:O} to {context.WindowEnd:O}");
        builder.AppendLine($"Evidence coverage: {context.Coverage:F4}");
        builder.AppendLine("Evidence records (ID | kind | timestamp | summary):");
        foreach (var evidence in context.Evidence)
            builder.Append(evidence.Id).Append(" | ").Append(evidence.Kind).Append(" | ")
                .Append(evidence.At.ToString("O", CultureInfo.InvariantCulture)).Append(" | ")
                .AppendLine(OperationsAdvisorService.Safe(evidence.Summary, 600));
        return builder.ToString();
    }

    private const string SystemPrompt = """
You are an industrial operations investigation assistant. You are advisory-only and must never claim to execute control actions.
Use only the supplied evidence. Do not invent tags, incidents, alarms, causes, measurements or timelines.
Return strict JSON with exactly these fields:
{
  "observedFacts": ["fact grounded in evidence"],
  "hypotheses": ["possible explanation, clearly phrased as a hypothesis"],
  "citationIds": ["exact evidence IDs used"],
  "confidence": 0.0,
  "humanReviewRequired": ["specific checks a human should perform"]
}
Confidence must be 0..1. If evidence is insufficient, return fewer/no hypotheses and explain the gap in humanReviewRequired.
Never recommend bypassing interlocks, safety systems, permits, LOTO, protections or operator authorization.
""";
}

public sealed class OperationsInvestigationRequest
{
    public string? Question { get; set; }
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public string? AssetId { get; set; }
    public int? MaximumEvidence { get; set; }
}

public sealed record OperationsInvestigationResult(InvestigationContext Context, AdvisoryResponse Advisory);

public static class OperationsAdvisorEndpoints
{
    public static void MapOperationsAdvisorEndpoints(this WebApplication app)
    {
        app.MapPost("/api/ai/operations-investigate", Investigate)
            .RequireAuthorization(RbacPolicies.RequireSupervisor);
    }

    private static async Task<IResult> Investigate(
        OperationsAdvisorService service,
        OperationsInvestigationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.InvestigateAsync(request, cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }
}

public static class OperationsAdvisorRuntimeRegistration
{
    public static IServiceCollection AddOperationsAdvisorRuntime(this IServiceCollection services)
    {
        services.AddSingleton<DeepSeekOperationsAdvisoryProvider>();
        services.AddSingleton<IOperationsAdvisoryProvider>(provider =>
            provider.GetRequiredService<DeepSeekOperationsAdvisoryProvider>());
        services.AddSingleton<OperationsAdvisorService>();
        services.Configure<JsonOptions>(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, OperationsAdvisorJsonContext.Default));
        return services;
    }

    public static WebApplication MapOperationsAdvisorRuntime(this WebApplication app)
    {
        app.MapOperationsAdvisorEndpoints();
        return app;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(OperationsInvestigationRequest))]
[JsonSerializable(typeof(OperationsInvestigationResult))]
[JsonSerializable(typeof(InvestigationContext))]
[JsonSerializable(typeof(AdvisoryResponse))]
[JsonSerializable(typeof(EvidenceReference))]
internal sealed partial class OperationsAdvisorJsonContext : JsonSerializerContext;
