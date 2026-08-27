using EdgeGateway.Core.Deployment;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class ConfigurationRetirementDeploymentTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "edge-config-retirement-" + Guid.NewGuid().ToString("N"));
    private SqliteConnectionFactory _factory = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        _factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={Path.Combine(_directory, "gateway.db")}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
        await new SqliteMigrator(_factory).MigrateAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Signed_removals_retire_and_deactivate_without_deleting_history_bearing_rows()
    {
        var tags = new SqliteTagRepository(_factory);
        await tags.AddAsync(new TagDefinition
        {
            TagId = "line.pressure",
            Name = "Pressure",
            Enabled = true,
            Writable = true,
        });

        var scada = new SqliteScadaEngineeringRepository(_factory);
        await scada.SaveDraftAsync(
            new ScadaScreen { Id = "overview", Name = "Overview" },
            "{\"widgets\":[{\"id\":\"value\",\"x\":0,\"y\":0,\"w\":10,\"h\":10}]}",
            "engineer",
            "initial");
        await scada.PublishAsync("overview", "admin", "release");
        var template = await scada.SaveTemplateAsync(new ScadaTemplate
        {
            Id = "pump-faceplate",
            Name = "Pump",
            Kind = ScadaTemplateKinds.Faceplate,
            DocumentJson = "{\"roles\":[\"RunStatus\"]}",
        }, "engineer");
        await scada.PublishTemplateAsync(template.Id, "admin");

        var domains = new List<ConfigurationDomainChange>
        {
            Removal("Tags", "line.pressure"),
            new("SCADA engineering", 0, 2, 0, [],
                ["screen:overview", "template:pump-faceplate"], []),
        };
        var plan = new ConfigurationApplyPlan(
            1, "plan", "package", "1.0.0", new string('a', 64), new string('b', 64),
            "admin", "commissioning change", DateTimeOffset.UtcNow,
            ConfigurationApplyPlanStates.ActivationQueued, true, 3, [], domains);

        ConfigurationRetirementDeployment.ApplyRemovals(
            _factory, plan, "admin", "commissioning change", "package");

        var retiredTag = await tags.GetByTagIdAsync("line.pressure");
        Assert.NotNull(retiredTag);
        Assert.False(retiredTag.Enabled);
        Assert.False(retiredTag.Writable);
        var retiredScreen = await scada.GetScreenAsync("overview");
        Assert.NotNull(retiredScreen);
        Assert.Equal("Archived", retiredScreen.Lifecycle);
        Assert.Null(retiredScreen.PublishedRevision);
        var retiredTemplate = (await scada.GetTemplatesAsync()).Single(x => x.Id == template.Id);
        Assert.Null(retiredTemplate.PublishedRevision);

        var records = new ConfigurationRetirementStore(_factory).List();
        Assert.Contains(records, x => x.Domain == ConfigurationRetirementDomains.Tags && x.Identity == "line.pressure");
        Assert.Contains(records, x => x.Domain == ConfigurationRetirementDomains.ScadaScreens && x.Identity == "overview");
        Assert.Contains(records, x => x.Domain == ConfigurationRetirementDomains.ScadaTemplates && x.Identity == "pump-faceplate");
        Assert.All(records, x => Assert.Equal("package", x.SourcePackageId));
    }

    [Fact]
    public void Active_projection_excludes_retired_identities_and_reactivation_is_explicit()
    {
        var store = new ConfigurationRetirementStore(_factory);
        store.Retire(ConfigurationRetirementDomains.Tags, "old", "admin", "replaced", "package", "new");
        var target = new PortableConfigurationDocument
        {
            Tags =
            [
                new TagDefinition { TagId = "old", Name = "Old" },
                new TagDefinition { TagId = "new", Name = "New" },
            ],
        };

        var active = store.ActiveProjection(target);

        Assert.Equal("new", Assert.Single(active.Tags).TagId);
        var retirement = Assert.Single(store.List());
        Assert.Equal("new", retirement.ReplacementId);
        ConfigurationRetirementDeployment.ReactivateTargetIdentities(_factory, new PortableConfigurationDocument
        {
            Tags = [new TagDefinition { TagId = "old", Name = "Old" }],
        });
        Assert.Empty(store.List());
    }

    private static ConfigurationDomainChange Removal(string domain, string identity) =>
        new(domain, 0, 1, 0, [], [identity], []);
}
