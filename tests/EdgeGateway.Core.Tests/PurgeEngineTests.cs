using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace EdgeGateway.Core.Tests;

/// <summary>
/// <see cref="PurgeBackgroundService"/> denetim/alarm log saklama motorunu
/// gerçek (geçici) bir SQLite veritabanına karşı doğrular:
///   • <c>tag_write_logs</c>: yaş sınırından (AuditMaxAgeDays) eski kayıtlar silinir.
///   • <c>alarm_events</c>: yaşlı kayıtlar silinir ANCAK aktif alarmlar (ActiveUnack/
///     ActiveAck) yaşına bakılmaksızın korunur; yeni kayıtlar korunur.
/// Disk basıncı düşük (%10) ve SensorData onay damgası yok → SensorData purge
/// no-op olur; test yalnızca denetim/alarm temizliğini izole eder.
/// </summary>
public sealed class PurgeEngineTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;

    public PurgeEngineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"purge-test-{Guid.NewGuid():N}.db");
        var options = Options.Create(new SqliteOptions
        {
            ConnectionString = $"Data Source={_dbPath}",
        });
        _factory = new SqliteConnectionFactory(options, NullLogger<SqliteConnectionFactory>.Instance);

        CreateSchema();
    }

    private void CreateSchema()
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS tag_write_logs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                tag_id TEXT NOT NULL,
                node_id TEXT NOT NULL DEFAULT '',
                old_value REAL NULL,
                new_value REAL NOT NULL,
                user_id TEXT NOT NULL DEFAULT 'operator',
                status TEXT NOT NULL DEFAULT 'Success',
                error_message TEXT NULL,
                timestamp TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS alarm_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                rule_id TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                rule_name TEXT NOT NULL DEFAULT '',
                severity TEXT NOT NULL DEFAULT 'Warning',
                alarm_type TEXT NOT NULL DEFAULT 'High',
                state TEXT NOT NULL DEFAULT 'ActiveUnack',
                value_at_trigger REAL NOT NULL DEFAULT 0,
                threshold_value REAL NOT NULL DEFAULT 0,
                triggered_at TEXT NOT NULL,
                cleared_at TEXT NULL,
                acknowledged_at TEXT NULL,
                acknowledged_by TEXT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private void InsertWriteLog(string tagId, DateTimeOffset timestamp)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO tag_write_logs (tag_id, new_value, timestamp) VALUES ($t, 1.0, $ts);";
        cmd.Parameters.AddWithValue("$t", tagId);
        cmd.Parameters.AddWithValue("$ts", timestamp.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertAlarmEvent(string ruleId, string state, DateTimeOffset triggeredAt)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO alarm_events (rule_id, tag_id, state, triggered_at) VALUES ($r, 'tag1', $s, $ts);";
        cmd.Parameters.AddWithValue("$r", ruleId);
        cmd.Parameters.AddWithValue("$s", state);
        cmd.Parameters.AddWithValue("$ts", triggeredAt.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private long Count(string table)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private long CountWhere(string sql)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (long)(cmd.ExecuteScalar() ?? 0L);
    }

    private PurgeBackgroundService BuildService(int auditMaxAgeDays = 90)
    {
        // Disk %10 dolu → normal kural (SensorData). SensorData onay damgası yok →
        // SensorData purge 0 satır. Yalnızca denetim/alarm temizliği test edilir.
        var diskMonitor = Substitute.For<IDiskMonitor>();
        diskMonitor
            .GetUsagePercentageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(10.0));

        var syncRepo = Substitute.For<ISyncStatusRepository>();
        syncRepo
            .GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SyncStatusRecord?>(null));

        var options = Options.Create(new PurgeOptions
        {
            DiskPath = "/tmp",
            MaxAgeDays = 30,
            AuditMaxAgeDays = auditMaxAgeDays,
        });

        return new PurgeBackgroundService(
            diskMonitor, syncRepo, _factory, options, NullLogger<PurgeBackgroundService>.Instance);
    }

    // ---- Testler --------------------------------------------------------

    [Fact]
    public async Task Purge_DeletesAuditLogs_OlderThanRetention()
    {
        InsertWriteLog("old", DateTimeOffset.UtcNow.AddDays(-100));   // > 90 gün → silinmeli
        InsertWriteLog("recent", DateTimeOffset.UtcNow.AddDays(-1));  // < 90 gün → korunmalı

        await BuildService(auditMaxAgeDays: 90).RunAsync();

        Assert.Equal(1, Count("tag_write_logs"));
        Assert.Equal(1, CountWhere("SELECT COUNT(*) FROM tag_write_logs WHERE tag_id = 'recent';"));
        Assert.Equal(0, CountWhere("SELECT COUNT(*) FROM tag_write_logs WHERE tag_id = 'old';"));
    }

    [Fact]
    public async Task Purge_DeletesClearedAlarms_ButKeepsActiveAndRecent()
    {
        InsertAlarmEvent("old-cleared", "Cleared", DateTimeOffset.UtcNow.AddDays(-100));     // sil
        InsertAlarmEvent("old-active", "ActiveUnack", DateTimeOffset.UtcNow.AddDays(-100));  // KORU (aktif)
        InsertAlarmEvent("old-active-ack", "ActiveAck", DateTimeOffset.UtcNow.AddDays(-120));// KORU (aktif)
        InsertAlarmEvent("recent-cleared", "Cleared", DateTimeOffset.UtcNow.AddDays(-1));    // KORU (yeni)

        await BuildService(auditMaxAgeDays: 90).RunAsync();

        Assert.Equal(3, Count("alarm_events"));
        Assert.Equal(0, CountWhere("SELECT COUNT(*) FROM alarm_events WHERE rule_id = 'old-cleared';"));
        Assert.Equal(1, CountWhere("SELECT COUNT(*) FROM alarm_events WHERE rule_id = 'old-active';"));
        Assert.Equal(1, CountWhere("SELECT COUNT(*) FROM alarm_events WHERE rule_id = 'old-active-ack';"));
        Assert.Equal(1, CountWhere("SELECT COUNT(*) FROM alarm_events WHERE rule_id = 'recent-cleared';"));
    }

    [Fact]
    public async Task Purge_WithNoOldData_DeletesNothing()
    {
        InsertWriteLog("fresh", DateTimeOffset.UtcNow.AddDays(-5));
        InsertAlarmEvent("fresh-alarm", "Cleared", DateTimeOffset.UtcNow.AddDays(-5));

        var svc = BuildService(auditMaxAgeDays: 90);
        await svc.RunAsync();

        Assert.Equal(1, Count("tag_write_logs"));
        Assert.Equal(1, Count("alarm_events"));
    }

    [Fact]
    public async Task Purge_RecordsLastRunMetadata()
    {
        InsertWriteLog("old", DateTimeOffset.UtcNow.AddDays(-200));

        var svc = BuildService(auditMaxAgeDays: 90);
        await svc.RunAsync();

        Assert.NotNull(svc.LastRunAt);
        Assert.True(svc.LastDeletedRows >= 1, "En az bir eski denetim kaydı silinmeli.");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                var path = _dbPath + suffix;
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Geçici dosya temizliği başarısız olsa da testi bozma.
            }
        }
    }
}
