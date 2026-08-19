using EdgeGateway.Core.Intelligence;

namespace EdgeGateway.Core.Tests;

public sealed class P23OperationsAdvisorTests
{
    [Fact]
    public async Task Provider_failure_fallback_is_advisory_and_requires_human_review()
    {
        var now = DateTimeOffset.UtcNow;
        var context = InvestigationContextPolicy.Create("Why stop?", [], now.AddHours(-1), now);

        var response = await new UnavailableOperationsAdvisoryProvider().InvestigateAsync(context);

        Assert.Empty(response.Hypotheses);
        Assert.NotEmpty(response.HumanReviewRequired);
        Assert.Equal(0, response.Confidence);
        Assert.Contains(response.HumanReviewRequired, item => item.Contains("human", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Context_is_bounded_deterministic_and_reports_partial_coverage()
    {
        var now = DateTimeOffset.UtcNow;
        var evidence = Enumerable.Range(0, 600)
            .Select(i => new EvidenceReference(
                i.ToString(),
                "alarm",
                now.AddSeconds(-600 + i),
                "alarm",
                "/api/alarms"));

        var context = InvestigationContextPolicy.Create(
            "What changed?",
            evidence,
            now.AddHours(-1),
            now,
            500);

        Assert.Equal(500, context.Evidence.Count);
        Assert.Equal(decimal.Divide(500, 600), context.Coverage);
        Assert.Contains(context.CoverageGaps, gap => gap.Contains("bounded", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("100", context.Evidence[0].Id);
        Assert.Equal("599", context.Evidence[^1].Id);
    }

    [Fact]
    public void Empty_context_reports_zero_coverage_without_inventing_evidence()
    {
        var now = DateTimeOffset.UtcNow;
        var context = InvestigationContextPolicy.Create(
            "What happened?",
            [],
            now.AddHours(-2),
            now);

        Assert.Empty(context.Evidence);
        Assert.Equal(0, context.Coverage);
        Assert.Contains(context.CoverageGaps, gap => gap.Contains("No evidence", StringComparison.Ordinal));
    }
}
