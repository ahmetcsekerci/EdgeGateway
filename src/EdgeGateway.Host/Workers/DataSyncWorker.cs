using System.Diagnostics;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Workers;

/// <summary>
/// ACK tabanlı yedekleme/senkronizasyon Worker'ı.
/// SQLite'dan watermark ile yeni kayıtları çeker, dış hedefe (NAS/S3)
/// gönderir ve başarılı ACK sonrası watermark'ı ilerletir.
/// Dual-threshold purge tetiklemesi de bu worker üzerinden yapılır.
/// </summary>
public sealed class DataSyncWorker : BackgroundService
{
    private readonly ISyncTarget _syncTarget;
    private readonly ISyncStatusRepository _syncRepo;
    private readonly ISqliteBatchWriter _batchWriter;
    private readonly IRetentionEngine _retentionEngine;
    private readonly IDiskMonitor _diskMonitor;
    private readonly IMonitoringService _monitoringService;
    private readonly IGatewayLeadership _leadership;
    private readonly ILogger<DataSyncWorker> _logger;

    private readonly int _syncIntervalSeconds = 60;
    private readonly int _batchSize = 500;
    private readonly string _tableName = "SensorData";

    public DataSyncWorker(
        ISyncTarget syncTarget,
        ISyncStatusRepository syncRepo,
        ISqliteBatchWriter batchWriter,
        IRetentionEngine retentionEngine,
        IDiskMonitor diskMonitor,
        IMonitoringService monitoringService,
        IGatewayLeadership leadership,
        ILogger<DataSyncWorker> logger)
    {
        _syncTarget = syncTarget;
        _syncRepo = syncRepo;
        _batchWriter = batchWriter;
        _retentionEngine = retentionEngine;
        _diskMonitor = diskMonitor;
        _monitoringService = monitoringService;
        _leadership = leadership;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("DataSyncWorker başlatıldı. Aralık: {Interval}s, BatchSize: {BatchSize}",
            _syncIntervalSeconds, _batchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_syncIntervalSeconds), stoppingToken);

                if (!_leadership.IsReady || !_leadership.IsLeader)
                {
                    continue;
                }

                var diskUsage = await _diskMonitor.GetUsagePercentageAsync("/data", stoppingToken);
                if (diskUsage > 80)
                {
                    _logger.LogWarning("Disk kullanımı %{Usage} - acil purge tetikleniyor.", diskUsage);
                    await _retentionEngine.RunAsync(stoppingToken);
                }

                await SyncBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "DataSyncWorker döngü hatası.");
            }
        }

        _logger.LogInformation("DataSyncWorker durdu.");
    }

    private async Task SyncBatchAsync(CancellationToken ct)
    {
        var status = await _syncRepo.GetAsync(_tableName, ct);
        var lastAck = status?.LastAcknowledgedTimestamp;

        // Watermark'tan sonraki yeni kayıtları SQLite'dan getir
        var newRecords = await GetRecordsAfterTimestampAsync(lastAck, _batchSize, ct);
        if (newRecords.Count == 0)
        {
            _logger.LogTrace("Senkronize edilecek yeni kayıt yok.");
            return;
        }

        _logger.LogInformation("{Count} yeni kayıt senkronize ediliyor (watermark: {Watermark}).",
            newRecords.Count, lastAck);

        var result = await _syncTarget.PushAsync(newRecords, ct);

        var now = DateTimeOffset.UtcNow;
        var syncStatus = new SyncStatusRecord
        {
            TableName = _tableName,
            LastSyncAttempt = now,
            LastSyncSuccess = result.Success,
        };

        if (result.Success)
        {
            // Başarılı ACK → watermark'ı en son kaydın timestamp'ine ilerlet
            syncStatus.LastAcknowledgedTimestamp = newRecords.Max(r => r.Timestamp);
            _logger.LogInformation("Senkronizasyon başarılı. Yeni watermark: {Watermark}",
                syncStatus.LastAcknowledgedTimestamp);
        }
        else
        {
            _logger.LogError("Senkronizasyon başarısız: {Error}", result.ErrorMessage);
        }

        await _syncRepo.UpsertAsync(syncStatus, ct);
    }

    // SQLite izleme servisi üzerinden veri çekme
    private async Task<IReadOnlyList<SensorRecord>> GetRecordsAfterTimestampAsync(
        DateTimeOffset? afterTimestamp, int limit, CancellationToken ct)
    {
        // Burada gerçek implementasyon SQLite'dan doğrudan sorgu çeker.
        // Şimdilik IMonitoringService üzerinden simüle edeceğiz.
        // Gerçek üretimde: Dapper ile doğrudan sorgu yapılmalı.
        var snapshots = await _monitoringService.GetLatestSnapshotsAsync(ct);
        if (snapshots.Count == 0) return Array.Empty<SensorRecord>();

        var records = snapshots
            .Where(s => afterTimestamp == null || s.Timestamp > afterTimestamp)
            .OrderBy(s => s.Timestamp)
            .Take(limit)
            .Select(s => new SensorRecord
            {
                TagId = s.TagId,
                Timestamp = s.Timestamp ?? DateTimeOffset.UtcNow,
                Value = s.Value ?? 0.0,
                Quality = s.Quality
            })
            .ToList();

        return records.AsReadOnly();
    }
}
