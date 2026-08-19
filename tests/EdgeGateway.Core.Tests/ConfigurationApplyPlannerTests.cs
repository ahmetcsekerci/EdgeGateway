using EdgeGateway.Host.Deployment;

namespace EdgeGateway.Core.Tests;

public sealed class ConfigurationApplyPlannerTests
{
    [Fact]
    public void Change_set_is_order_independent_for_properties_and_reports_entity_changes()
    {
        const string current = """
        {
          "connections": [],
          "tags": [{"tagId":"A","name":"Before","unit":"bar"}],
          "dataRoutes": [],
          "sites": [],
          "assets": [],
          "devices": [],
          "assetTemplates": [],
          "layouts": [],
          "scadaEngineering": {"screens":[],"templates":[]},
          "alarmRules": [],
          "runtime": {"deadband":0.5,"mqttHost":"broker"}
        }
        """;
        const string target = """
        {
          "runtime": {"mqttHost":"broker","deadband":0.5},
          "alarmRules": [],
          "scadaEngineering": {"templates":[],"screens":[]},
          "layouts": [],
          "assetTemplates": [],
          "devices": [],
          "assets": [],
          "sites": [],
          "dataRoutes": [],
          "tags": [
            {"unit":"bar","name":"After","tagId":"A"},
            {"tagId":"B","name":"New","unit":"C"}
          ],
          "connections": []
        }
        """;

        var changes = ConfigurationChangeSetBuilder.Compare(
            ConfigurationSemanticNormalizer.Normalize(current),
            ConfigurationSemanticNormalizer.Normalize(target));
        var tags = changes.Single(x => x.Domain == "Tags");
        var runtime = changes.Single(x => x.Domain == "Runtime settings");
        var scada = changes.Single(x => x.Domain == "SCADA engineering");

        Assert.Equal(["B"], tags.AddedIds);
        Assert.Equal(["A"], tags.ChangedIds);
        Assert.Empty(tags.RemovedIds);
        Assert.Equal(2, tags.TotalChanges);
        Assert.Equal(0, runtime.TotalChanges);
        Assert.Equal(0, scada.TotalChanges);
    }

    [Fact]
    public void Runtime_change_is_reported_as_domain_change()
    {
        const string current = """{"connections":[],"tags":[],"dataRoutes":[],"sites":[],"assets":[],"devices":[],"assetTemplates":[],"layouts":[],"scadaEngineering":{},"alarmRules":[],"runtime":{"deadband":0.5}}""";
        const string target = """{"connections":[],"tags":[],"dataRoutes":[],"sites":[],"assets":[],"devices":[],"assetTemplates":[],"layouts":[],"scadaEngineering":{},"alarmRules":[],"runtime":{"deadband":1.0}}""";

        var runtime = ConfigurationChangeSetBuilder.Compare(
                ConfigurationSemanticNormalizer.Normalize(current),
                ConfigurationSemanticNormalizer.Normalize(target))
            .Single(x => x.Domain == "Runtime settings");

        Assert.Equal(1, runtime.ChangedCount);
        Assert.Equal(["<domain>"], runtime.ChangedIds);
    }
}
