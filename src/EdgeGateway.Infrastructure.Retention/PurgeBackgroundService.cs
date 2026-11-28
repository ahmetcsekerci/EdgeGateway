using Dapper;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

[module: DapperAot]

namespace EdgeGateway.Infrastructure.Retention;

/// <summary>
/// Disk basıncına göre veri saklama ve acil temizleme (purge) işlemini
/// <see cref="PurgeOptions.CheckInterval"/> aralıklarıyla periyodik olarak çalıştıran
/// arka plan servisi. Aynı zamanda <see cref="IRetentionEngine"/> sözleşmesini
/// uygulayarak temizlemeyi senkron olarak da başlatabilir.
/// </summary>
public sealed class PurgeBackgroundService : BackgroundService, IRetentionEngine
{
    private readonly IDiskMonitor _diskMonitor;
    private readonly ISyncStatusRepository _syncStatusRepository;
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly PurgeOptions _options;
    private readonly ILogger<PurgeBackgroundService> _logger;
    private readonly IGatewayLeadership? _leadership;
    private readonly IDemoModeSettings? _demoSettings;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private static readonly TimeSpan DemoCheckInterval = TimeSpan.FromMinutes(5);
    private const int DemoBatchSize = 5000;

    /// <summary>Son purge çalışmasının zamanı (izleme için).</summary>
    public DateTimeOffset? LastRunAt { get; private set; }

    /// <summary>Son purge çalışmasında silinen satır sayısı (izleme için).</summary>
    public long LastDeletedRows { get; private set; }

    /// <summary>Son purge çalışmasında uygulanan kural açıklaması (izleme için).</summary>
    public string LastRule { get; private set; } = string.Empty;

    public PurgeBackgroundService(
        IDiskMonitor diskMonitor,
        ISyncStatusRepository syncStatusRepository,
        ISqliteConnectionFactory connectionFactory,
        IOptions<PurgeOptions> options,
        ILogger<PurgeBackgroundService> logger,
        IGatewayLeadership? leadership = null,
        IDemoModeSettings? demoSettings = null)
    {
        _diskMonitor = diskMonitor;
        _syncStatusRepository = syncStatusRepository;
        _connectionFactory = connectionFactory;
        _options = options.Value;
        _logger = logger;
        _leadership = leadership;
        _demoSettings = demoSettings;
    }

    /// <summary>Wake on enable; on disable, wait until the current demo batch has stopped.</summary>
    public async Task NotifyDemoModeChangedAsync(CancellationToken ct = default)
    {
        if (_demoSettings?.DemoMode == true)
        {
            try { _wake.Release(); }
            catch (SemaphoreFullException) { /* A check is already pending. */ }
        }
        else
        {
            await _runGate.WaitAsync(ct);
            _runGate.Release();
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        _logger.LogInformation(
            "PurgeBackgroundService başlatıldı. CheckInterval: {Interval}, DiskPath: {Path}, MaxAgeDays: {MaxAge}",
            _options.CheckInterval, _options.DiskPath, _options.MaxAgeDays);

        // İlk çalıştırma hemen yapılır; sonraki çalıştırmalar CheckInterval ile.
        do
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Purge döngüsünde beklenmeyen hata oluştu.");
            }
        }
        while (await WaitForNextCheckAsync(stoppingToken));

        _logger.LogInformation("PurgeBackgroundService durduruldu.");
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        await _runGate.WaitAsync(cancellationToken);
        try { await RunCoreAsync(cancellationToken); }
        finally { _runGate.Release(); }
    }

    private async Task<bool> WaitForNextCheckAsync(CancellationToken ct)
    {
        try
        {
            await _wake.WaitAsync(_demoSettings?.DemoMode == true ? DemoCheckInterval : _options.CheckInterval, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
    }

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        if (_leadership is { IsReady: false } or { IsLeader: false })
        {
            _logger.LogDebug("HA passive instance skipped retention processing.");
            return;
        }

        var usage = await _diskMonitor.GetUsagePercentageAsync(_options.DiskPath, cancellationToken);

        long deleted;
        string rule;

        if (_demoSettings?.DemoMode == true)
        {
            rule = "Demo: telemetry older than 48 hours (sync acknowledgement not required)";
            deleted = await PurgeDemoHistoryAsync(cancellationToken);
        }
        else if (usage < 70)
        {
            rule = $"Normal (<%70): onaylı ve {_options.MaxAgeDays} günden eski kayıtlar";
            deleted = await PurgeBelow70Async(cancellationToken);
        }
        else if (usage < 85)
        {
            rule = "Uyarı (%70-%85): 14 günden eski onaylı kayıtlar";
            _logger.LogWarning("Disk doluluk %{Usage} uyarı eşiğine (%70) ulaştı.", usage);
            deleted = await PurgeAcknowledgedOlderThanAsync(TimeSpan.FromDays(14), cancellationToken);
        }
        else if (usage < 95)
        {
            rule = "Yüksek (%85-%95): tüm onaylı kayıtlar (yaş sınırı yok)";
            _logger.LogWarning("Disk doluluk %{Usage} yüksek seviyede (%85).", usage);
            deleted = await PurgeAllAcknowledgedAsync(cancellationToken);
        }
        else
        {
            rule = "Kritik (>=%95): en eski %20 FIFO";
            _logger.LogCritical("Disk doluluk %{Usage} kritik seviyede (>=%95); en eski %20 veri silinecek.", usage);
            deleted = await PurgeOldestTwentyPercentAsync(cancellationToken);
        }

        // Denetim/olay tabloları yaş temelli temizlenir (disk basıncından bağımsız).
        var auditDeleted = await PurgeAuditAndAlarmLogsAsync(cancellationToken);

        LastRunAt = DateTimeOffset.UtcNow;
        LastDeletedRows = deleted + auditDeleted;
        LastRule = rule;

        _logger.LogInformation(
            "Purge tamamlandı. Disk doluluk: %{Usage} | Kural: {Rule} | Silinen satır: {Deleted} (denetim/alarm: {Audit})",
            usage, rule, deleted + auditDeleted, auditDeleted);
    }

    private async Task<long> PurgeDemoHistoryAsync(CancellationToken ct)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-48).ToString("O");
        long total = 0;
        while (_demoSettings?.DemoMode == true)
        {
            ct.ThrowIfCancellationRequested();
            if (_leadership is { IsReady: false } or { IsLeader: false }) break;

            int deleted;
            using (var connection = _connectionFactory.CreateConnection())
            using (var command = connection.CreateCommand())
            {
                // Small committed batches let ingestion continue and allow the
                // toggle to stop a large historical backlog between batches.
                // julianday compares actual instants, including legacy offsets.
                command.CommandText = """
                    DELETE FROM SensorData WHERE Id IN (
                        SELECT Id FROM SensorData
                        WHERE julianday(Timestamp) < julianday($cutoff)
                        ORDER BY Id LIMIT $batchSize
                    );
                    """;
                command.Parameters.AddWithValue("$cutoff", cutoff);
                command.Parameters.AddWithValue("$batchSize", DemoBatchSize);
                deleted = await command.ExecuteNonQueryAsync(ct);
            }
            total += deleted;
            if (deleted < DemoBatchSize) break;
            await Task.Delay(10, ct);
        }
        return total;
    }

    /// <summary>
    /// <c>tag_write_logs</c> ve <c>alarm_events</c> tablolarından
    /// <see cref="PurgeOptions.AuditMaxAgeDays"/> günden eski kayıtları siler.
    /// Denetim izinin sınırsız büyümesini engeller. AKTİF alarmlar (ActiveUnack/
    /// ActiveAck) yaşına bakılmaksızın korunur. Tablo yoksa sessizce atlanır.
    /// </summary>
    private async Task<long> PurgeAuditAndAlarmLogsAsync(CancellationToken cancellationToken)
    {
        var days = _options.AuditMaxAgeDays > 0 ? _options.AuditMaxAgeDays : 90;
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days).ToString("O");

        long total = 0;

        using var connection = _connectionFactory.CreateConnection();

        try
        {
            // Yazma denetim izi — kesin yaş temelli.
            total += await connection.ExecuteAsync(
                "DELETE FROM tag_write_logs WHERE timestamp < @Cutoff;",
                new { Cutoff = cutoff });

            // Alarm olayları — yalnızca temizlenmiş (aktif olmayan) olaylar silinir.
            total += await connection.ExecuteAsync(
                """
                DELETE FROM alarm_events
                WHERE triggered_at < @Cutoff
                  AND state NOT IN ('ActiveUnack', 'ActiveAck');
                """,
                new { Cutoff = cutoff });

            if (total > 0)
            {
                _logger.LogInformation(
                    "Denetim/alarm saklama: {Days} günden eski {Count} kayıt silindi.", days, total);
            }
        }
        catch (Exception ex)
        {
            // Tablolar henüz oluşmamış olabilir (ilk açılış) — purge'ü bozmasın.
            _logger.LogWarning(ex, "Denetim/alarm log temizliği atlandı (tablo yok veya hata).");
        }

        return total;
    }

    /// <summary>
    /// %70 altı kuralı: SyncStatus'daki son onaylanan zaman damgasından eski VE
    /// <see cref="PurgeOptions.MaxAgeDays"/> günden yaşlı kayıtları siler.
    /// </summary>
    private async Task<long> PurgeBelow70Async(CancellationToken cancellationToken)
    {
        const string sensorDataTable = "SensorData";
        var syncStatus = await _syncStatusRepository.GetAsync(sensorDataTable, cancellationToken);
        if (syncStatus?.LastAcknowledgedTimestamp is not { } ackTs)
        {
            _logger.LogInformation("SensorData için onaylanmış zaman damgası yok; normal kuralda silinecek kayıt bulunamadı.");
            return 0;
        }

        var cutoff = DateTimeOffset.UtcNow.AddDays(-_options.MaxAgeDays);
        using var connection = _connectionFactory.CreateConnection();

        return await connection.ExecuteAsync(
            """
            DELETE FROM SensorData
            WHERE Timestamp < @AckTs AND Timestamp < @Cutoff;
            """,
            new { AckTs = ackTs.ToString("O"), Cutoff = cutoff.ToString("O") });
    }

    /// <summary>
    /// %70-%85 kuralı: belirtilen yaştan (varsayılan çağrı: 14 gün) eski OLAN onaylı kayıtları siler.
    /// </summary>
    private async Task<long> PurgeAcknowledgedOlderThanAsync(TimeSpan age, CancellationToken cancellationToken)
    {
        var syncStatus = await _syncStatusRepository.GetAsync("SensorData", cancellationToken);
        if (syncStatus?.LastAcknowledgedTimestamp is not { } ackTs)
        {
            _logger.LogInformation("SensorData için onaylanmış zaman damgası yok; silinecek kayıt bulunamadı.");
            return 0;
        }

        var cutoff = DateTimeOffset.UtcNow.AddDays(-age.TotalDays);
        using var connection = _connectionFactory.CreateConnection();

        return await connection.ExecuteAsync(
            """
            DELETE FROM SensorData
            WHERE Timestamp < @AckTs AND Timestamp < @Cutoff;
            """,
            new { AckTs = ackTs.ToString("O"), Cutoff = cutoff.ToString("O") });
    }

    /// <summary>
    /// %85-%95 kuralı: yaş sınırlaması olmaksızın onaylı tüm kayıtları siler.
    /// </summary>
    private async Task<long> PurgeAllAcknowledgedAsync(CancellationToken cancellationToken)
    {
        var syncStatus = await _syncStatusRepository.GetAsync("SensorData", cancellationToken);
        if (syncStatus?.LastAcknowledgedTimestamp is not { } ackTs)
        {
            _logger.LogInformation("SensorData için onaylanmış zaman damgası yok; silinecek kayıt bulunamadı.");
            return 0;
        }

        using var connection = _connectionFactory.CreateConnection();

        return await connection.ExecuteAsync(
            "DELETE FROM SensorData WHERE Timestamp < @AckTs;",
            new { AckTs = ackTs.ToString("O") });
    }

    /// <summary>
    /// >=%95 kuralı: onay durumuna bakmaksızın veritabanındaki en eski %20'lik
    /// dilimi FIFO sırasıyla siler (kritik seviye).
    /// </summary>
    private async Task<long> PurgeOldestTwentyPercentAsync(CancellationToken cancellationToken)
    {
        using var connection = _connectionFactory.CreateConnection();

        var total = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM SensorData;");
        if (total == 0)
        {
            return 0;
        }

        var limit = (long)Math.Ceiling(total / 5.0);
        _logger.LogCritical("Kritik temizleme: {Total} satırdan en eski {Limit} satır silinecek (FIFO).", total, limit);

        return await connection.ExecuteAsync(
            """
            DELETE FROM SensorData
            WHERE Id IN (
                SELECT Id FROM SensorData ORDER BY Id ASC LIMIT @Limit
            );
            """,
            new { Limit = limit });
    }
}
