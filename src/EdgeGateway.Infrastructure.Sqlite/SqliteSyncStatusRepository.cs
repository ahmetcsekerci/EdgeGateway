using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// <c>SyncStatus</c> tablosu üzerinde senkronizasyon durumunu okuyup yazan depo.
/// Okumalar AOT-güvenli string DTO üzerinden yapılır (string→DateTimeOffset dönüşümü
/// Native AOT Dapper row factory'sinde desteklenmez).
/// </summary>
public sealed class SqliteSyncStatusRepository : ISyncStatusRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteSyncStatusRepository(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <inheritdoc />
    public async Task<SyncStatusRecord?> GetAsync(string tableName, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        var row = await connection.QuerySingleOrDefaultAsync<SyncStatusRowDto>(
            """
            SELECT TableName, LastAcknowledgedTimestamp, LastSyncAttempt, LastSyncSuccess
            FROM SyncStatus
            WHERE TableName = @TableName;
            """,
            new { TableName = tableName });

        if (row is null)
        {
            return null;
        }

        return new SyncStatusRecord
        {
            TableName = row.TableName,
            LastAcknowledgedTimestamp = SqliteTimestampParser.ParseOrDefault(row.LastAcknowledgedTimestamp),
            LastSyncAttempt = SqliteTimestampParser.ParseOrDefault(row.LastSyncAttempt),
            LastSyncSuccess = row.LastSyncSuccess,
        };
    }

    /// <inheritdoc />
    public async Task UpsertAsync(SyncStatusRecord record, CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();

        await connection.ExecuteAsync(
            """
            INSERT INTO SyncStatus (TableName, LastAcknowledgedTimestamp, LastSyncAttempt, LastSyncSuccess)
            VALUES (@TableName, @LastAcknowledgedTimestamp, @LastSyncAttempt, @LastSyncSuccess)
            ON CONFLICT(TableName) DO UPDATE SET
                LastAcknowledgedTimestamp = excluded.LastAcknowledgedTimestamp,
                LastSyncAttempt = excluded.LastSyncAttempt,
                LastSyncSuccess = excluded.LastSyncSuccess;
            """,
            record);
    }
}
