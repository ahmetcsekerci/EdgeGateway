using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Alarm;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using EdgeGateway.Host.Modules;
using EdgeGateway.Host.Scada;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class C8AlarmConvergenceTests
{
    [Fact]
    public async Task C7_database_with_both_alarm_domains_migrates_idempotently_to_canonical_tables()
    {
        var path = Path.Combine(Path.GetTempPath(), $"c8-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(Options.Create(new SqliteOptions { ConnectionString = $"Data Source={path}" }), NullLogger<SqliteConnectionFactory>.Instance);
        try
        {
            var migrator = new SqliteMigrator(factory);
            await migrator.MigrateAsync();
            await using (var c = factory.CreateConnection())
            await using (var q = c.CreateCommand())
            {
                q.CommandText = """
                    INSERT INTO Tags(TagId,Name,AssetId,SemanticRole,CreatedAt,UpdatedAt) VALUES('pump.pressure','Pressure','asset-1','DischargePressure',@now,@now);
                    INSERT INTO AlarmRules(Id,TagId,Name,Operator,Threshold,Hysteresis,Severity,Description,CreatedAt,UpdatedAt) VALUES(42,'pump.pressure','Legacy high','GreaterThanOrEqual',80,5,2,'Pressure high',@now,@now);
                    INSERT INTO AlarmInstances(Id,RuleId,TagId,RuleName,Severity,State,TriggerValue,ThresholdValue,OccurredAt,AcknowledgedAt,AcknowledgedBy) VALUES(77,42,'pump.pressure','Legacy high',2,'Acknowledged',84,80,@now,@now,'operator-a');
                    INSERT INTO alarm_rules(id,tag_id,name,severity,alarm_type,threshold_value,deadband,is_enabled,created_at,updated_at) VALUES('scada-existing','pump.pressure','Existing low','Warning','Low',20,2,1,@now,@now);
                    INSERT INTO alarm_events(rule_id,tag_id,rule_name,severity,alarm_type,state,value_at_trigger,threshold_value,triggered_at) VALUES('scada-existing','pump.pressure','Existing low','Warning','Low','ClearedUnack',15,20,@now);
                    """;
                q.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
                await q.ExecuteNonQueryAsync();
            }

            await migrator.MigrateAsync();
            await migrator.MigrateAsync();

            await using var verify = factory.CreateConnection();
            await using var rules = verify.CreateCommand();
            rules.CommandText = "SELECT COUNT(*) FROM alarm_rules WHERE id IN ('scada-existing','legacy-alarmrule-42')";
            Assert.Equal(2L, (long)(await rules.ExecuteScalarAsync())!);
            await using var events = verify.CreateCommand();
            events.CommandText = "SELECT state||':'||acknowledged_by FROM alarm_events WHERE legacy_source='AlarmInstance' AND legacy_source_id='77'";
            Assert.Equal("ActiveAck:operator-a", (string)(await events.ExecuteScalarAsync())!);
            await using var count = verify.CreateCommand();
            count.CommandText = "SELECT COUNT(*) FROM alarm_events";
            Assert.Equal(2L, (long)(await count.ExecuteScalarAsync())!);
            await using var tag = verify.CreateCommand();
            tag.CommandText = "SELECT AssetId||':'||SemanticRole FROM Tags WHERE TagId='pump.pressure'";
            Assert.Equal("asset-1:DischargePressure", (string)(await tag.ExecuteScalarAsync())!);
        }
        finally { SqliteConnection.ClearAllPools(); foreach (var suffix in new[] { "", "-wal", "-shm" }) if (File.Exists(path + suffix)) File.Delete(path + suffix); }
    }

    [Fact]
    public void Alarms_module_owns_only_the_canonical_evaluator()
    {
        var module = EdgeGatewayModules.CreateCatalog().Modules.Single(x => x.Id == EdgeGatewayModules.Alarms);
        Assert.Equal(new[] { typeof(AlarmEvaluatorBootstrap) }, module.HostedServices);
        Assert.DoesNotContain(module.HostedServices, t => t.Name.Contains("Escalation", StringComparison.Ordinal));
    }
    [Theory]
    [InlineData("GET", "/api/alarms/definitions", RbacRoleLevel.Viewer)]
    [InlineData("GET", "/api/alarms/active", RbacRoleLevel.Viewer)]
    [InlineData("GET", "/api/alarms/history", RbacRoleLevel.Viewer)]
    [InlineData("GET", "/api/alarms/summary", RbacRoleLevel.Viewer)]
    [InlineData("POST", "/api/alarms/9/acknowledge", RbacRoleLevel.Operator)]
    [InlineData("POST", "/api/alarms/9/shelve", RbacRoleLevel.Operator)]
    [InlineData("POST", "/api/alarms/9/unshelve", RbacRoleLevel.Operator)]
    [InlineData("POST", "/api/alarms/definitions/r/suppress", RbacRoleLevel.Supervisor)]
    [InlineData("POST", "/api/alarms/definitions", RbacRoleLevel.Supervisor)]
    public void Canonical_api_has_server_side_role_boundaries(string method,string path,RbacRoleLevel expected)
        => Assert.Equal(expected, ApiAccessPolicy.MinimumRoleFor(method,path));

    [Fact]
    public void Production_composition_does_not_register_legacy_alarm_engine_or_escalation_worker()
    {
        var builder=WebApplication.CreateSlimBuilder();
        builder.Configuration["Sync:Enabled"]="false";
        ConfigureProductionSecurity(builder);
        builder.Services.AddSignalR(); builder.Services.AddSingleton(new RuntimeConfig()); builder.Services.AddSingleton(TimeProvider.System);
        var catalog=builder.AddEdgeGatewayModules(); using var app=builder.Build(); catalog.MapEndpoints(app);
        Assert.Null(app.Services.GetService<IAlarmEngine>());
        Assert.DoesNotContain(catalog.Modules.SelectMany(x=>x.HostedServices),x=>x==typeof(AlarmEscalationService)||x==typeof(AlarmEngine));
        var routes=((IEndpointRouteBuilder)app).DataSources.SelectMany(x=>x.Endpoints).OfType<RouteEndpoint>().Select(x=>x.RoutePattern.RawText).ToArray();
        Assert.Contains("/api/alarms/active",routes); Assert.Contains("/api/alarms/history",routes); Assert.Contains("/api/alarms/definitions",routes);
    }

    private static void ConfigureProductionSecurity(WebApplicationBuilder builder)
    {
        builder.Configuration["Jwt:Secret"] = "0123456789abcdef0123456789abcdef0123456789abcdef";
        builder.Configuration["Jwt:Username"] = "field-admin";
        builder.Configuration["Jwt:Password"] = "A-Strong-Field-Password-2026!";
        builder.Configuration["Ingress:RequireHttps"] = "true";
        builder.Configuration["ForwardedHeaders:KnownProxies"] = "172.31.237.10";
        builder.Configuration["OpcUa:AcceptUntrustedCertificates"] = "false";
    }
}
