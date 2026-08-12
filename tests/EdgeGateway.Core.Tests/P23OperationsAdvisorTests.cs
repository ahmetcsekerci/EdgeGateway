using EdgeGateway.Core.Intelligence;
namespace EdgeGateway.Core.Tests;
public sealed class P23OperationsAdvisorTests
{
    [Fact] public async Task Provider_failure_fallback_is_advisory_and_requires_human_review() { var now=DateTimeOffset.UtcNow; var context=InvestigationContextPolicy.Create("Why stop?",[],now.AddHours(-1),now); var response=await new UnavailableOperationsAdvisoryProvider().InvestigateAsync(context); Assert.Empty(response.Hypotheses); Assert.NotEmpty(response.HumanReviewRequired); Assert.Equal(0,response.Confidence); }
    [Fact] public void Context_is_bounded_and_cited() { var now=DateTimeOffset.UtcNow; var evidence=Enumerable.Range(0,600).Select(i=>new EvidenceReference(i.ToString(),"alarm",now.AddMinutes(-1),"alarm","/api/alarms/"+i)); var context=InvestigationContextPolicy.Create("What changed?",evidence,now.AddHours(-1),now,500); Assert.Equal(500,context.Evidence.Count); }
}
