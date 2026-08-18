using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Maintenance;

/// <summary>
/// Additive P16 schema initializer. Runs before the correlation worker and is
/// deliberately idempotent so existing field databases can be upgraded in place.
/// </summary>
public sealed class IncidentSchemaHostedService : IHostedService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger<IncidentSchemaHostedService> _logger;

    public IncidentSchemaHostedService(
        ISqliteConnectionFactory db,
        ILogger<IncidentSchemaHostedService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // SqliteConnectionFactory returns an already-open connection with the
        // gateway PRAGMA/journal policy applied.
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        await command.ExecuteNonQueryAsync(cancellationToken);
        _logger.LogInformation("P16 incident schema is ready.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS incidents (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            description TEXT NOT NULL DEFAULT '',
            state TEXT NOT NULL DEFAULT 'Open',
            asset_id TEXT NULL,
            root_cause TEXT NULL,
            resolution TEXT NULL,
            downtime_category TEXT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            resolved_at TEXT NULL,
            closed_at TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_incidents_state_created ON incidents(state, created_at DESC);
        CREATE INDEX IF NOT EXISTS IX_incidents_asset_state ON incidents(asset_id, state);

        CREATE TABLE IF NOT EXISTS incident_alarm_links (
            incident_id TEXT NOT NULL,
            alarm_id INTEGER NOT NULL,
            PRIMARY KEY(incident_id, alarm_id),
            FOREIGN KEY(incident_id) REFERENCES incidents(id)
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_incident_alarm_owner ON incident_alarm_links(alarm_id);
        CREATE INDEX IF NOT EXISTS IX_incident_alarm_incident ON incident_alarm_links(incident_id, alarm_id);

        CREATE TABLE IF NOT EXISTS incident_work_order_links (
            incident_id TEXT NOT NULL,
            work_order_id TEXT NOT NULL,
            PRIMARY KEY(incident_id, work_order_id),
            FOREIGN KEY(incident_id) REFERENCES incidents(id)
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_incident_workorder_owner ON incident_work_order_links(work_order_id);
        CREATE INDEX IF NOT EXISTS IX_incident_workorder_incident ON incident_work_order_links(incident_id, work_order_id);

        CREATE TABLE IF NOT EXISTS incident_audit (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            incident_id TEXT NOT NULL,
            at TEXT NOT NULL,
            actor TEXT NOT NULL DEFAULT 'system',
            action TEXT NOT NULL,
            detail TEXT NOT NULL DEFAULT '',
            FOREIGN KEY(incident_id) REFERENCES incidents(id),
            UNIQUE(incident_id, at, actor, action, detail)
        );
        CREATE INDEX IF NOT EXISTS IX_incident_audit_incident ON incident_audit(incident_id, at);
        """;
}
