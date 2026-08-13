using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// ACK-based historian replication. Rows are read from SensorData by monotonically
/// increasing database ID; the cursor advances only after the target acknowledges
/// the complete batch.
/// </summary>
public sealed class DataSyncWorker : BackgroundService
{
    private readonly ISyncTarget _syncTarget;
    private readonly ISyncStatusRepository _syncRepo;
    private readonly ISqliteConnectionFactory _database;
    private readonly IRetentionEngine _retentionEngine;
    private readonly IDiskMonitor _diskMonitor;
    private readonly IGatewayLeadership _leadership;
    private readonly ILogger<DataSyncWorker> _logger;
    private readonly TimeSpan _syncInterval;
    private const int BatchSize = 500;
    private const string TableName = "SensorData";

    public DataSyncWorker(ISyncTarget syncTarget, ISyncStatusRepository syncRepo,
        ISqliteConnectionFactory database, IRetentionEngine retentionEngine,
        IDiskMonitor diskMonitor, IGatewayLeadership leadership,
        IOptions<SyncOptions> options, ILogger<DataSyncWorker> logger)
    {
        _syncTarget = syncTarget;
        _syncRepo = syncRepo;
        _database = database;
        _retentionEngine = retentionEngine;
        _diskMonitor = diskMonitor;
        _leadership = leadership;
        _syncInterval = TimeSpan.FromSeconds(options.Value.IntervalSeconds);
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_syncInterval, stoppingToken);
                if (!_leadership.IsReady || !_leadership.IsLeader) continue;

                if (await _diskMonitor.GetUsagePercentageAsync("/data", stoppingToken) > 80)
                    await _retentionEngine.RunAsync(stoppingToken);

                await SyncBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "DataSyncWorker loop failed."); }
        }
    }

    internal async Task SyncBatchAsync(CancellationToken ct)
    {
        var previous = await _syncRepo.GetAsync(TableName, ct);
        var lastAckId = previous?.LastAcknowledgedId ?? 0L;
        var records = await ReadAfterIdAsync(lastAckId, BatchSize, ct);
        if (records.Count == 0) return;

        var result = await _syncTarget.PushAsync(records, ct);
        var status = new SyncStatusRecord
        {
            TableName = TableName,
            LastAcknowledgedId = previous?.LastAcknowledgedId,
            LastAcknowledgedTimestamp = previous?.LastAcknowledgedTimestamp,
            LastSyncAttempt = DateTimeOffset.UtcNow,
            LastSyncSuccess = result.Success,
            LastError = result.Success ? null : result.ErrorMessage,
            RetryState = result.Success ? "Idle" : "RetryPending",
        };

        if (result.Success)
        {
            var last = records[^1];
            if (last.Id is null) throw new InvalidOperationException("Historian row has no durable ID.");
            status.LastAcknowledgedId = last.Id.Value;
            status.LastAcknowledgedTimestamp = last.Timestamp;
            _logger.LogInformation("Historian sync ACK: {Count} rows, cursor={Cursor}.", records.Count, last.Id);
        }
        else
        {
            _logger.LogError("Historian sync failed; cursor remains {Cursor}: {Error}", lastAckId, result.ErrorMessage);
        }

        await _syncRepo.UpsertAsync(status, ct);
    }

    private async Task<IReadOnlyList<SensorRecord>> ReadAfterIdAsync(long afterId, int limit, CancellationToken ct)
    {
        using var connection = _database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, TagId, Timestamp, Value, Quality, CreatedAt
            FROM SensorData
            WHERE Id > @AfterId
            ORDER BY Id ASC
            LIMIT @Limit;
            """;
        command.Parameters.AddWithValue("@AfterId", afterId);
        command.Parameters.AddWithValue("@Limit", limit);

        var result = new List<SensorRecord>(limit);
        using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new SensorRecord
            {
                Id = reader.GetInt64(0),
                TagId = reader.GetString(1),
                Timestamp = DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Value = reader.GetDouble(3),
                Quality = (Quality)reader.GetInt32(4),
                CreatedAt = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            });
        }
        return result;
    }
}
