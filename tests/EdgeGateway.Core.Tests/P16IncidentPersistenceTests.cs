using EdgeGateway.Core.Models;
using EdgeGateway.Host.Maintenance;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class P16IncidentPersistenceTests
{
    [Fact]
    public async Task Incident_schema_and_repository_are_idempotent_and_restart_safe()
    {
        var path = Path.Combine(Path.GetTempPath(), $"p16-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={path}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        try
        {
            await new SqliteMigrator(factory).MigrateAsync();
            var schema = new IncidentSchemaHostedService(factory, NullLogger<IncidentSchemaHostedService>.Instance);
            await schema.StartAsync(default);
            await schema.StartAsync(default);

            // SqliteConnectionFactory returns an already-open connection.
            await using (var connection = factory.CreateConnection())
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO alarm_rules(id,tag_id,name,severity,alarm_type,threshold_value,deadband,is_enabled,created_at,updated_at)
                    VALUES('rule-p16','pump.pressure','Pump pressure high','Critical','High',80,2,1,@now,@now);
                    INSERT INTO alarm_events(rule_id,tag_id,rule_name,severity,alarm_type,state,value_at_trigger,threshold_value,triggered_at)
                    VALUES('rule-p16','pump.pressure','Pump pressure high','Critical','High','ActiveUnack',92,80,@now);
                    """;
                cmd.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
                await cmd.ExecuteNonQueryAsync();
            }

            long alarmId;
            await using (var connection = factory.CreateConnection())
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT id FROM alarm_events WHERE rule_id='rule-p16'";
                alarmId = (long)(await cmd.ExecuteScalarAsync())!;
            }

            var repo = new SqliteIncidentRepository(factory);
            var now = DateTimeOffset.UtcNow;
            var created = new Incident
            {
                Title = "Pump pressure high",
                AssetId = "pump-01",
                AlarmIds = [alarmId],
                WorkOrderIds = ["wo-1"],
                CreatedAt = now,
                UpdatedAt = now,
                Audit = [new IncidentAuditEntry(now, "alarm-engine", "created", $"alarm:{alarmId}")]
            };
            created = await repo.CreateAsync(created);

            var byAlarm = await repo.FindByAlarmAsync(alarmId);
            Assert.NotNull(byAlarm);
            Assert.Equal(created.Id, byAlarm!.Id);
            Assert.Equal(new[] { alarmId }, byAlarm.AlarmIds);
            Assert.Equal(new[] { "wo-1" }, byAlarm.WorkOrderIds);
            Assert.Single(byAlarm.Audit);

            var byRule = await repo.FindActiveByAlarmRuleAsync("rule-p16");
            Assert.Equal(created.Id, byRule?.Id);

            IncidentLifecycle.UpdateDiagnosis(created, "blocked discharge", "valve cleared", "Process", "supervisor", now.AddMinutes(1));
            created = (await repo.UpdateAsync(created))!;
            var afterRestart = new SqliteIncidentRepository(factory);
            var reloaded = await afterRestart.GetByIdAsync(created.Id);
            Assert.Equal("blocked discharge", reloaded?.RootCause);
            Assert.Equal("valve cleared", reloaded?.Resolution);
            Assert.Equal("Process", reloaded?.DowntimeCategory);
            Assert.Equal(2, reloaded?.Audit.Count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }

    [Fact]
    public async Task A_single_alarm_occurrence_can_have_only_one_incident_owner()
    {
        var path = Path.Combine(Path.GetTempPath(), $"p16-owner-{Guid.NewGuid():N}.db");
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions { ConnectionString = $"Data Source={path}" }),
            NullLogger<SqliteConnectionFactory>.Instance);
        try
        {
            await new SqliteMigrator(factory).MigrateAsync();
            await new IncidentSchemaHostedService(factory, NullLogger<IncidentSchemaHostedService>.Instance).StartAsync(default);
            var repo = new SqliteIncidentRepository(factory);
            var first = await repo.CreateAsync(new Incident { Title = "A", AlarmIds = [42] });

            var conflict = await Assert.ThrowsAsync<InvalidOperationException>(
                () => repo.CreateAsync(new Incident { Title = "B", AlarmIds = [42] }));
            Assert.Contains(first.Id, conflict.Message, StringComparison.Ordinal);

            var all = await repo.GetAllAsync();
            Assert.Single(all);
            Assert.Equal(first.Id, all[0].Id);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(path + suffix)) File.Delete(path + suffix);
        }
    }
}
