using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Migration;

public sealed class MigrationSchemaHostedService : IHostedService
{
    private readonly ISqliteConnectionFactory _db;
    private readonly ILogger<MigrationSchemaHostedService> _logger;

    public MigrationSchemaHostedService(ISqliteConnectionFactory db, ILogger<MigrationSchemaHostedService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var connection = _db.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        await command.ExecuteNonQueryAsync(cancellationToken);
        _logger.LogInformation("Brownfield migration shadow-validation schema is ready.");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS migration_projects (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            source_system TEXT NOT NULL,
            scope TEXT NOT NULL DEFAULT '',
            state TEXT NOT NULL DEFAULT 'Draft',
            required_parity_percent REAL NOT NULL DEFAULT 99.5,
            required_coverage_percent REAL NOT NULL DEFAULT 100.0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_migration_projects_state ON migration_projects(state, updated_at DESC);

        CREATE TABLE IF NOT EXISTS migration_tag_mappings (
            id TEXT PRIMARY KEY,
            project_id TEXT NOT NULL,
            legacy_tag TEXT NOT NULL,
            edge_tag_id TEXT NOT NULL,
            absolute_tolerance REAL NOT NULL DEFAULT 0.01,
            relative_tolerance_percent REAL NOT NULL DEFAULT 0.1,
            max_age_seconds INTEGER NOT NULL DEFAULT 10,
            enabled INTEGER NOT NULL DEFAULT 1,
            engineering_unit TEXT NOT NULL DEFAULT '',
            updated_at TEXT NOT NULL,
            FOREIGN KEY(project_id) REFERENCES migration_projects(id) ON DELETE CASCADE,
            UNIQUE(project_id, legacy_tag),
            UNIQUE(project_id, edge_tag_id)
        );
        CREATE INDEX IF NOT EXISTS IX_migration_mapping_project ON migration_tag_mappings(project_id, legacy_tag);

        CREATE TABLE IF NOT EXISTS migration_reference_latest (
            project_id TEXT NOT NULL,
            legacy_tag TEXT NOT NULL,
            value REAL NOT NULL,
            timestamp TEXT NOT NULL,
            quality TEXT NOT NULL DEFAULT 'Good',
            PRIMARY KEY(project_id, legacy_tag),
            FOREIGN KEY(project_id) REFERENCES migration_projects(id) ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS IX_migration_reference_project ON migration_reference_latest(project_id, timestamp DESC);
        """;
}
