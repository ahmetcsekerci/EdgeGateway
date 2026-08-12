using EdgeGateway.Host.Ai;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class AiExecutionSafetyTests
{
    [Theory]
    [InlineData("/api/ai/actions/execute")]
    [InlineData("/api/ai/control/write")]
    [InlineData("/api/ai/command")]
    [InlineData("/api/ai/actuate/pump-1")]
    [InlineData("/api/ai/setpoint")]
    public void DirectAiOperationalRoutes_AreRejectedByPolicy(string path)
    {
        Assert.True(AiExecutionSafetyPolicy.IsDirectExecutionAttempt(new PathString(path)));
    }

    [Theory]
    [InlineData("/api/ai/status")]
    [InlineData("/api/ai/query")]
    [InlineData("/api/ai/anomaly/score")]
    [InlineData("/api/ai/alarm-rationalization")]
    [InlineData("/api/ai/generate-scada")]
    [InlineData("/api/ai/control-explanation")]
    [InlineData("/api/tags/42/write")]
    public void AdvisoryOrHumanControlRoutes_AreNotMisclassified(string path)
    {
        Assert.False(AiExecutionSafetyPolicy.IsDirectExecutionAttempt(new PathString(path)));
    }

    [Fact]
    public void AiStatus_DefaultsToAdvisoryOnlyHumanApprovalPolicy()
    {
        var status = new AiStatusResponse();

        Assert.Equal("advisory-only", status.ExecutionMode);
        Assert.False(status.DirectExecutionAllowed);
        Assert.True(status.HumanApprovalRequired);
        Assert.Contains("select-before-operate", status.HumanControlFlow, StringComparison.OrdinalIgnoreCase);
    }
}
