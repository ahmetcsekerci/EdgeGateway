namespace EdgeGateway.Core.Intelligence;

public sealed record EvidenceReference(string Id, string Kind, DateTimeOffset At, string Summary, string SourcePath);
public sealed record InvestigationContext(string Question, IReadOnlyList<EvidenceReference> Evidence,
    DateTimeOffset WindowStart, DateTimeOffset WindowEnd, decimal Coverage, IReadOnlyList<string> CoverageGaps);
public sealed record AdvisoryResponse(IReadOnlyList<string> ObservedFacts, IReadOnlyList<string> Hypotheses,
    IReadOnlyList<EvidenceReference> Citations, decimal Confidence, IReadOnlyList<string> HumanReviewRequired);

/// <summary>Provider boundary has no control-plane dependency and returns advice only.</summary>
public interface IOperationsAdvisoryProvider
{
    Task<AdvisoryResponse> InvestigateAsync(InvestigationContext context, CancellationToken cancellationToken = default);
}

public sealed class UnavailableOperationsAdvisoryProvider : IOperationsAdvisoryProvider
{
    public Task<AdvisoryResponse> InvestigateAsync(InvestigationContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AdvisoryResponse(
            ["The optional AI provider is unavailable; data ingestion and control services are unaffected."], [], context.Evidence,
            0, ["A human must review evidence and authorize every operational action."]));
}

public static class InvestigationContextPolicy
{
    public static InvestigationContext Create(string question, IEnumerable<EvidenceReference> evidence,
        DateTimeOffset from, DateTimeOffset to, int maximumEvidence = 500)
    {
        if (string.IsNullOrWhiteSpace(question)) throw new ArgumentException("Question is required.");
        if (to <= from || to - from > TimeSpan.FromDays(31)) throw new ArgumentException("Investigation window must be positive and at most 31 days.");
        var items = evidence.Where(e => e.At >= from && e.At < to).OrderBy(e => e.At).Take(maximumEvidence).ToList();
        return new(question.Trim(), items, from, to, items.Count == 0 ? 0 : 1, items.Count == 0 ? ["No evidence was available for the requested window."] : []);
    }
}
