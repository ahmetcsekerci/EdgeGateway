namespace EdgeGateway.Core.Intelligence;

public sealed record EvidenceReference(string Id, string Kind, DateTimeOffset At, string Summary, string SourcePath);
public sealed record InvestigationContext(
    string Question,
    IReadOnlyList<EvidenceReference> Evidence,
    DateTimeOffset WindowStart,
    DateTimeOffset WindowEnd,
    decimal Coverage,
    IReadOnlyList<string> CoverageGaps);
public sealed record AdvisoryResponse(
    IReadOnlyList<string> ObservedFacts,
    IReadOnlyList<string> Hypotheses,
    IReadOnlyList<EvidenceReference> Citations,
    decimal Confidence,
    IReadOnlyList<string> HumanReviewRequired);

/// <summary>Provider boundary has no control-plane dependency and returns advice only.</summary>
public interface IOperationsAdvisoryProvider
{
    Task<AdvisoryResponse> InvestigateAsync(InvestigationContext context, CancellationToken cancellationToken = default);
}

public sealed class UnavailableOperationsAdvisoryProvider : IOperationsAdvisoryProvider
{
    public Task<AdvisoryResponse> InvestigateAsync(
        InvestigationContext context,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new AdvisoryResponse(
            ["The optional AI provider is unavailable; data ingestion and control services are unaffected."],
            [],
            context.Evidence,
            0,
            ["A human must review evidence and authorize every operational action."]));
}

public static class InvestigationContextPolicy
{
    public static InvestigationContext Create(
        string question,
        IEnumerable<EvidenceReference> evidence,
        DateTimeOffset from,
        DateTimeOffset to,
        int maximumEvidence = 500)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new ArgumentException("Question is required.");
        if (to <= from || to - from > TimeSpan.FromDays(31))
            throw new ArgumentException("Investigation window must be positive and at most 31 days.");
        if (maximumEvidence is < 1 or > 2_000)
            throw new ArgumentOutOfRangeException(nameof(maximumEvidence), "Maximum evidence must be between 1 and 2000.");

        var eligible = evidence
            .Where(item => item.At >= from && item.At < to)
            .OrderByDescending(item => item.At)
            .ThenBy(item => item.Kind, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToList();

        var items = eligible
            .Take(maximumEvidence)
            .OrderBy(item => item.At)
            .ThenBy(item => item.Kind, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .ToList();

        var gaps = new List<string>();
        if (eligible.Count == 0)
            gaps.Add("No evidence was available for the requested window.");
        if (eligible.Count > items.Count)
            gaps.Add($"Evidence was bounded to the newest {items.Count} of {eligible.Count} eligible records.");

        var coverage = eligible.Count == 0
            ? 0m
            : decimal.Divide(items.Count, eligible.Count);

        return new InvestigationContext(
            question.Trim(),
            items,
            from,
            to,
            coverage,
            gaps);
    }
}
