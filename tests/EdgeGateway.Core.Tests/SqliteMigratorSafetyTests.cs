using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class SqliteMigratorSafetyTests
{
    [Fact]
    public async Task RepeatedMigration_PreservesCustomerProtocolTagsAndHistory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "edgegateway-migration",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "customer.db");
        var factory = new SqliteConnectionFactory(
            Options.Create(new SqliteOptions
            {
                ConnectionString = $"Data Source={databasePath}",
            }),
            NullLogger<SqliteConnectionFactory>.Instance);
        var migrator = new SqliteMigrator(factory);

        try
        {
            await migrator.MigrateAsync();
            await using (var connection = factory.CreateConnection())
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO Tags
                        (TagId, Name, Protocol, CreatedAt, UpdatedAt)
                    VALUES
                        ('ns=2;s=Customer.Pump.Speed', 'Customer OPC UA', 'opcua', @now, @now),
                        ('HR40001', 'Customer Modbus', 'modbus', @now, @now),
                        ('factory/line1/temperature', 'Customer MQTT', 'mqtt', @now, @now);

                    INSERT INTO SensorData
                        (TagId, Timestamp, Value, Quality, CreatedAt)
                    SELECT TagId, @now, 42, 0, @now FROM Tags;

                    INSERT INTO alarm_events
                        (rule_id, tag_id, triggered_at)
                    SELECT 'rule-' || Id, TagId, @now FROM Tags;

                    INSERT INTO tag_write_logs
                        (tag_id, new_value, timestamp)
                    SELECT TagId, 42, @now FROM Tags;
                    """;
                command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
                await command.ExecuteNonQueryAsync();
            }

            // Schema reconciliation is run again after every restored HA replica.
            // It must never classify customer naming conventions as demo data.
            await migrator.MigrateAsync();

            await using var verify = factory.CreateConnection();
            foreach (var table in new[] { "Tags", "SensorData", "alarm_events", "tag_write_logs" })
            {
                await using var count = verify.CreateCommand();
                count.CommandText = $"SELECT COUNT(*) FROM {table};";
                Assert.Equal(3L, (long)(await count.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
