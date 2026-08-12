using EdgeGateway.Core.Analytics; using EdgeGateway.Core.Models;
namespace EdgeGateway.Core.Tests;
public sealed class P22ReliabilityAnalyticsTests
{
    [Fact] public void Missing_data_produces_null_not_fabricated_metric() { var now=DateTimeOffset.UtcNow; var report=ReliabilityAnalytics.Calculate([],now.AddHours(-1),now); Assert.Null(report.Mttr.Value); Assert.Equal(0,report.Mttr.Coverage.Ratio); }
    [Fact] public void Pareto_is_deterministic_and_reports_coverage() { var now=DateTimeOffset.UtcNow; var data=new[]{new Incident{CreatedAt=now.AddMinutes(-20),ResolvedAt=now.AddMinutes(-10),RootCause="Bearing",DowntimeCategory="Mechanical"},new Incident{CreatedAt=now.AddMinutes(-8)}}; var report=ReliabilityAnalytics.Calculate(data,now.AddHours(-1),now); Assert.Equal(10,report.DowntimePareto[0].DowntimeMinutes); Assert.Equal(2,report.Mttr.Coverage.EligibleRecords); Assert.Equal(1,report.Mttr.Coverage.UsedRecords); }
}
