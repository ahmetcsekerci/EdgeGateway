using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>SyncStatus</c> tablosu üzerinde senkronizasyon durumunu okuyup yazan depo.
/// </summary>
public sealed class SqliteSyncStatusRepository : ISyncStatusRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteSyncStatusRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<SyncStatusRecord?> GetAsync(string tableName, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var row = await connection.QuerySingleOrDefaultAsync<SyncStatusRowDto>(
            """
            SELECT TableName, LastAcknowledgedId, LastAcknowledgedTimestamp, LastSyncAttempt, LastSyncSuccess
            FROM SyncStatus
            WHERE TableName = @TableName;
            """,
            new { TableName = tableName });

        if (row is null) return null;

        return new SyncStatusRecord
        {
            TableName = row.TableName,
            LastAcknowledgedId = row.LastAcknowledgedId,
            LastAcknowledgedTimestamp = SqliteTimestampParser.ParseOrDefault(row.LastAcknowledgedTimestamp),
            LastSyncAttempt = SqliteTimestampParser.ParseOrDefault(row.LastSyncAttempt),
            LastSyncSuccess = row.LastSyncSuccess,
        };
    }

    public async Task UpsertAsync(SyncStatusRecord record, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        await connection.ExecuteAsync(
            """
            INSERT INTO SyncStatus (TableName, LastAcknowledgedId, LastAcknowledgedTimestamp, LastSyncAttempt, LastSyncSuccess)
            VALUES (@TableName, @LastAcknowledgedId, @LastAcknowledgedTimestamp, @LastSyncAttempt, @LastSyncSuccess)
            ON CONFLICT(TableName) DO UPDATE SET
                LastAcknowledgedId = excluded.LastAcknowledgedId,
                LastAcknowledgedTimestamp = excluded.LastAcknowledgedTimestamp,
                LastSyncAttempt = excluded.LastSyncAttempt,
                LastSyncSuccess = excluded.LastSyncSuccess;
            """,
            record);
    }

    private sealed class SyncStatusRowDto
    {
        public string TableName { get; set; } = string.Empty;
        public long? LastAcknowledgedId { get; set; }
        public string? LastAcknowledgedTimestamp { get; set; }
        public string? LastSyncAttempt { get; set; }
        public bool LastSyncSuccess { get; set; }
    }
}
