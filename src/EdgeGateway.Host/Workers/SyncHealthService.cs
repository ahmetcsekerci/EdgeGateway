using EdgeGateway.Core.Abstractions;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Workers;

public sealed record SyncHealthSnapshot(
    bool Enabled,
    string? Target,
    long PendingRows,
    long? LastAcknowledgedRow,
    DateTimeOffset? LastSuccess,
    string? LastError,
    string RetryState);

public sealed class SyncHealthService
{
    private const string TableName = "SensorData";
    private readonly SyncOptions _options;
    private readonly ISyncStatusRepository _statusRepository;
    private readonly ISqliteConnectionFactory _database;
    private string? _lastError;
    private string _retryState;

    public SyncHealthService(
        IOptions<SyncOptions> options,
        ISyncStatusRepository statusRepository,
        ISqliteConnectionFactory database)
    {
        _options = options.Value;
        _statusRepository = statusRepository;
        _database = database;
        _retryState = _options.Enabled ? "Waiting" : "Disabled";
    }

    public void RecordAttempt(bool success, string? error)
    {
        _lastError = success ? null : error;
        _retryState = success ? "Idle" : "RetryPending";
    }

    public async Task<SyncHealthSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var status = await _statusRepository.GetAsync(TableName, cancellationToken);
        var acknowledged = status?.LastAcknowledgedId ?? 0;
        using var connection = _database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM SensorData WHERE Id > @Acknowledged;";
        command.Parameters.AddWithValue("@Acknowledged", acknowledged);
        var pending = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));

        return new SyncHealthSnapshot(
            _options.Enabled,
            _options.Enabled ? _options.Target : null,
            pending,
            status?.LastAcknowledgedId,
            status?.LastSyncSuccess == true ? status.LastSyncAttempt : null,
            _lastError,
            _retryState);
    }
}
