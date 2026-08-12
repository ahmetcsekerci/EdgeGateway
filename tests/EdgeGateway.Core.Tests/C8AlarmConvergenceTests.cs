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
}
