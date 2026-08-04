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
            Address TEXT NOT NULL DEFAULT '',
            DataType TEXT NOT NULL DEFAULT 'float',
            Protocol TEXT NOT NULL DEFAULT '',
            AdapterInstance TEXT NOT NULL DEFAULT '',
            ScanRateMs INTEGER NOT NULL DEFAULT 0,
            Deadband REAL NOT NULL DEFAULT 0,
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

    /// <summary>
    /// Mevcut veritabanlarına sonradan eklenen sütunlar.
    /// <c>CREATE TABLE IF NOT EXISTS</c> var olan tabloyu değiştirmediğinden,
    /// eski kurulumlar bu ALTER adımlarıyla yükseltilir.
    /// </summary>
    private static readonly (string Table, string Column, string Definition)[] ColumnMigrations =
    [
        ("Tags", "Address", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "DataType", "TEXT NOT NULL DEFAULT 'float'"),
        ("Tags", "Protocol", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "AdapterInstance", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "ScanRateMs", "INTEGER NOT NULL DEFAULT 0"),
        ("Tags", "Deadband", "REAL NOT NULL DEFAULT 0"),
    ];

    /// <summary>Şema betiğini çalıştırarak tabloları ve indeksleri oluşturur.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        connection.Open();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = SchemaScript;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await ApplyColumnMigrationsAsync(connection, cancellationToken);
    }

    /// <summary>Eksik sütunları tespit edip ekler (idempotent).</summary>
    private static async Task ApplyColumnMigrationsAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        foreach (var group in ColumnMigrations.GroupBy(m => m.Table))
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = $"PRAGMA table_info({group.Key});";
                using var reader = await pragma.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    // PRAGMA table_info sütunları: cid, name, type, notnull, dflt_value, pk
                    existing.Add(reader.GetString(1));
                }
            }

            foreach (var (table, column, definition) in group)
            {
                if (existing.Contains(column))
                {
                    continue;
                }

                using var alter = connection.CreateCommand();
                alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
                await alter.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }
}