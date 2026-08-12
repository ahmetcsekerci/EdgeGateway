using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>Persists the durable historian replication cursor.</summary>
public sealed class SqliteSyncStatusRepository : ISyncStatusRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaReady;

    public SqliteSyncStatusRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<SyncStatusRecord?> GetAsync(string tableName, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);
        using var connection = _connectionFactory.CreateConnection();
        var row = await connection.QuerySingleOrDefaultAsync<SyncStatusRowDto>(
            """
            SELECT TableName, LastAcknowledgedId, LastAcknowledgedTimestamp, LastSyncAttempt,
                   LastSyncSuccess, LastError, RetryState
            FROM SyncStatus WHERE TableName = @TableName;
            """, new { TableName = tableName });

        return row is null ? null : new SyncStatusRecord
        {
            TableName = row.TableName,
            LastAcknowledgedId = row.LastAcknowledgedId,
            LastAcknowledgedTimestamp = SqliteTimestampParser.ParseOrDefault(row.LastAcknowledgedTimestamp),
            LastSyncAttempt = SqliteTimestampParser.ParseOrDefault(row.LastSyncAttempt),
            LastSyncSuccess = row.LastSyncSuccess,
            LastError = row.LastError,
            RetryState = row.RetryState,
        };
    }

    public async Task UpsertAsync(SyncStatusRecord record, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);
        using var connection = _connectionFactory.CreateConnection();
        await connection.ExecuteAsync(
            """
            INSERT INTO SyncStatus (TableName, LastAcknowledgedId, LastAcknowledgedTimestamp, LastSyncAttempt,
                                    LastSyncSuccess, LastError, RetryState)
            VALUES (@TableName, @LastAcknowledgedId, @LastAcknowledgedTimestamp, @LastSyncAttempt,
                    @LastSyncSuccess, @LastError, @RetryState)
            ON CONFLICT(TableName) DO UPDATE SET
                LastAcknowledgedId = excluded.LastAcknowledgedId,
                LastAcknowledgedTimestamp = excluded.LastAcknowledgedTimestamp,
                LastSyncAttempt = excluded.LastSyncAttempt,
                LastSyncSuccess = excluded.LastSyncSuccess,
                LastError = excluded.LastError,
                RetryState = excluded.RetryState;
            """, record);
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) return;
        await _schemaGate.WaitAsync(ct);
        try
        {
            if (_schemaReady) return;
            using var connection = _connectionFactory.CreateConnection();
            connection.Open();
            var columns = (await connection.QueryAsync<string>("SELECT name FROM pragma_table_info('SyncStatus');")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!columns.Contains("LastAcknowledgedId"))
            {
                await connection.ExecuteAsync("ALTER TABLE SyncStatus ADD COLUMN LastAcknowledgedId INTEGER NULL;");
            }
            if (!columns.Contains("LastError"))
            {
                await connection.ExecuteAsync("ALTER TABLE SyncStatus ADD COLUMN LastError TEXT NULL;");
            }
            if (!columns.Contains("RetryState"))
            {
                await connection.ExecuteAsync("ALTER TABLE SyncStatus ADD COLUMN RetryState TEXT NOT NULL DEFAULT 'Waiting';");
            }
            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private sealed class SyncStatusRowDto
    {
        public string TableName { get; set; } = string.Empty;
        public long? LastAcknowledgedId { get; set; }
        public string? LastAcknowledgedTimestamp { get; set; }
        public string? LastSyncAttempt { get; set; }
        public bool LastSyncSuccess { get; set; }
        public string? LastError { get; set; }
        public string RetryState { get; set; } = "Waiting";
    }
}
