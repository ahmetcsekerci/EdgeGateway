namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Başlangıçta çalıştırılan basit şema/migration betiği çalıştırıcısı.
/// <c>SensorData</c>, <c>SyncStatus</c>, <c>Tags</c>, <c>AlarmRules</c>
/// ve <c>AlarmInstances</c> tablolarını (varsa dokunmadan) oluşturur.
/// </summary>
public sealed class SqliteMigrator
{
    private const string SchemaScript = """
        PRAGMA journal_mode=WAL;

        CREATE TABLE IF NOT EXISTS SensorData (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL,
            Timestamp TEXT NOT NULL,
            Value REAL NOT NULL,
            Quality INTEGER NOT NULL,
            CreatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_SensorData_TagId_Timestamp
            ON SensorData (TagId, Timestamp);

        CREATE INDEX IF NOT EXISTS IX_SensorData_Timestamp
            ON SensorData (Timestamp);

        CREATE TABLE IF NOT EXISTS SyncStatus (
            TableName TEXT NOT NULL PRIMARY KEY,
            LastAcknowledgedTimestamp TEXT NULL,
            LastSyncAttempt TEXT NULL,
            LastSyncSuccess INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS Tags (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL UNIQUE,
            Name TEXT NOT NULL DEFAULT '',
            Description TEXT NOT NULL DEFAULT '',
            Unit TEXT NOT NULL DEFAULT '',
            Enabled INTEGER NOT NULL DEFAULT 1,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_Tags_TagId
            ON Tags (TagId);

        CREATE TABLE IF NOT EXISTS AlarmRules (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL,
            Name TEXT NOT NULL DEFAULT '',
            ConditionType TEXT NOT NULL DEFAULT 'Threshold',
            Operator TEXT NOT NULL DEFAULT 'GreaterThan',
            Threshold REAL NOT NULL DEFAULT 0,
            Hysteresis REAL NOT NULL DEFAULT 0,
            DelaySeconds INTEGER NOT NULL DEFAULT 0,
            Severity INTEGER NOT NULL DEFAULT 1,
            Enabled INTEGER NOT NULL DEFAULT 1,
            Description TEXT NOT NULL DEFAULT '',
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_AlarmRules_TagId
            ON AlarmRules (TagId);

        CREATE TABLE IF NOT EXISTS AlarmInstances (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            RuleId INTEGER NOT NULL,
            TagId TEXT NOT NULL,
            RuleName TEXT NOT NULL DEFAULT '',
            Severity INTEGER NOT NULL DEFAULT 1,
            State TEXT NOT NULL DEFAULT 'Active',
            TriggerValue REAL NOT NULL DEFAULT 0,
            ThresholdValue REAL NOT NULL DEFAULT 0,
            OccurredAt TEXT NOT NULL,
            AcknowledgedAt TEXT NULL,
            AcknowledgedBy TEXT NULL,
            ClearedAt TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_AlarmInstances_State_Severity
            ON AlarmInstances (State, Severity);
        """;


    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteMigrator(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <summary>Şema betiğini çalıştırarak tabloları ve indeksleri oluşturur.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = SchemaScript;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}