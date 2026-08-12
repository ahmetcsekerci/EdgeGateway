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

    public SyncHealthService(
        IOptions<SyncOptions> options,
        ISyncStatusRepository statusRepository,
        ISqliteConnectionFactory database)
    {
        _options = options.Value;
        _statusRepository = statusRepository;
        _database = database;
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
            _options.Enabled ? SafeTargetIdentity(_options.Target) : null,
            pending,
            status?.LastAcknowledgedId,
            status?.LastSyncSuccess == true ? status.LastSyncAttempt : null,
            status?.LastError,
            _options.Enabled ? status?.RetryState ?? "Waiting" : "Disabled");
    }

    private static string? SafeTargetIdentity(string? target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return null;
        var safe = new UriBuilder(uri) { UserName = "", Password = "", Query = "", Fragment = "" };
        return safe.Uri.GetLeftPart(UriPartial.Path);
    }
}
