using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Reporting;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.HighAvailability;

/// <summary>
/// Paylaşılan bir SQLite koordinasyon dosyasında atomik, süreli liderlik lease'i
/// tutar. Lider, çevrimiçi SQLite backup API'siyle WAL dâhil tutarlı bir anlık
/// görüntü yayımlar; pasif örnek bunu kendi veritabanına uygular.
/// </summary>
public sealed class GatewayLeadershipService : BackgroundService, IGatewayLeadership, IHaReplicationBarrier
{
    private const string LeaseName = "gateway-active";
    private const string ManifestFileName = "replication.manifest";

    private readonly HaOptions _options;
    private readonly ISqliteConnectionFactory _database;
    private readonly SqliteMigrator _databaseMigrator;
    private readonly ReportingRepository _reportingRepository;
    private readonly RuntimeConfig _runtimeConfig;
    private readonly ILogger<GatewayLeadershipService> _logger;
    private readonly string _ownerToken = Guid.NewGuid().ToString("N");
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _replicationGate = new(1, 1);

    private bool _isReady;
    private bool _isLeader;
    private string? _leaderInstanceId;
    private long _epoch;
    private DateTimeOffset? _leaseExpiresAtUtc;
    private DateTimeOffset? _lastHeartbeatAtUtc;
    private DateTimeOffset? _lastRoleChangeAtUtc;
    private DateTimeOffset? _lastReplicationAtUtc;
    private long _lastReplicatedBytes;
    private string? _lastReplicationError;
    private long _publishedGeneration;
    private long _appliedEpoch;
    private long _appliedGeneration;

    public GatewayLeadershipService(
        IOptions<HaOptions> options,
        ISqliteConnectionFactory database,
        SqliteMigrator databaseMigrator,
        ReportingRepository reportingRepository,
        RuntimeConfig runtimeConfig,
        ILogger<GatewayLeadershipService> logger)
    {
        _options = Normalize(options.Value);
        _database = database;
        _databaseMigrator = databaseMigrator;
        _reportingRepository = reportingRepository;
        _runtimeConfig = runtimeConfig;
        _logger = logger;

        if (!_options.Enabled)
        {
            _isReady = true;
            _isLeader = true;
            _leaderInstanceId = _options.InstanceId;
            _lastRoleChangeAtUtc = DateTimeOffset.UtcNow;
            _ready.TrySetResult();
        }
    }

    public bool IsEnabled => _options.Enabled;
    public bool IsReady { get { lock (_stateLock) return _isReady; } }
    public bool IsLeader
    {
        get
        {
            lock (_stateLock)
            {
                // Never trust a locally cached role beyond its distributed lease.
                // This property is read directly by alarm/report/ingestion gates,
                // so side effects stop even if the leadership loop is delayed.
                return _isLeader && (!_options.Enabled
                    || _leaseExpiresAtUtc is { } expiry && expiry > DateTimeOffset.UtcNow);
            }
        }
    }
    public string InstanceId => _options.InstanceId;
    public string? LeaderInstanceId { get { lock (_stateLock) return _leaderInstanceId; } }
    public long Epoch { get { lock (_stateLock) return _epoch; } }
    public DateTimeOffset? LeaseExpiresAtUtc { get { lock (_stateLock) return _leaseExpiresAtUtc; } }
    public DateTimeOffset? LastHeartbeatAtUtc { get { lock (_stateLock) return _lastHeartbeatAtUtc; } }
    public DateTimeOffset? LastRoleChangeAtUtc { get { lock (_stateLock) return _lastRoleChangeAtUtc; } }
    public DateTimeOffset? LastReplicationAtUtc { get { lock (_stateLock) return _lastReplicationAtUtc; } }
    public long LastReplicatedBytes { get { lock (_stateLock) return _lastReplicatedBytes; } }
    public string? LastReplicationError { get { lock (_stateLock) return _lastReplicationError; } }

    public Task WaitUntilReadyAsync(CancellationToken ct = default) =>
        _ready.Task.WaitAsync(ct);

    /// <inheritdoc />
    public async Task<bool> FlushBeforeSideEffectAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            return IsLeader;
        }

        if (!IsLeader)
        {
            return false;
        }

        await _replicationGate.WaitAsync(ct);
        try
        {
            return IsLeader && await PublishReplicaAsync(ct) && IsLeader;
        }
        finally
        {
            _replicationGate.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(1000, stoppingToken);
        if (!_options.Enabled)
        {
            _logger.LogInformation("HA disabled; instance {InstanceId} runs as standalone active.", InstanceId);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_options.CoordinationPath))!);
        Directory.CreateDirectory(_options.ReplicationPath);
        await InitializeCoordinationDatabaseAsync(stoppingToken);

        _logger.LogInformation(
            "HA started: instance={InstanceId}, lease={Lease}s, heartbeat={Heartbeat}s, coordination={Path}",
            InstanceId, _options.LeaseDurationSeconds, _options.HeartbeatIntervalSeconds, _options.CoordinationPath);

        try
        {
            // Lease renewal must never wait behind a potentially large SQLite
            // online backup. The independent loops share only short SQLite
            // coordination transactions and are fenced by epoch at commit time.
            await Task.WhenAll(
                RunLeadershipLoopAsync(stoppingToken),
                RunReplicationLoopAsync(stoppingToken));
        }
        finally
        {
            await ReleaseLeaseBestEffortAsync();
        }
    }

    private async Task RunLeadershipLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await UpdateLeadershipAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                HandleCoordinatorFailure(ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.HeartbeatIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task RunReplicationLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await WaitUntilReadyAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _replicationGate.WaitAsync(stoppingToken);
                try
                {
                    if (IsLeader)
                    {
                        await PublishReplicaAsync(stoppingToken);
                    }
                    else if (_options.ApplyReplicaWhilePassive)
                    {
                        await ApplyReplicaAsync(stoppingToken);
                    }
                }
                finally
                {
                    _replicationGate.Release();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                RecordReplicationFailure(ex);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.ReplicationIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task InitializeCoordinationDatabaseAsync(CancellationToken ct)
    {
        await using var connection = OpenCoordinationConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            -- The coordinator is intentionally rollback-journal based. WAL shared
            -- memory is not safe on common network filesystems, while this tiny
            -- lease database only needs short BEGIN IMMEDIATE transactions.
            PRAGMA journal_mode=DELETE;
            PRAGMA synchronous=FULL;
            PRAGMA busy_timeout=5000;

            CREATE TABLE IF NOT EXISTS ha_leases (
                lease_name TEXT PRIMARY KEY,
                leader_instance_id TEXT NOT NULL,
                owner_token TEXT NOT NULL DEFAULT '',
                lease_expires_at_utc TEXT NOT NULL,
                epoch INTEGER NOT NULL,
                updated_at_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ha_heartbeats (
                instance_id TEXT PRIMARY KEY,
                role TEXT NOT NULL,
                epoch INTEGER NOT NULL,
                heartbeat_at_utc TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(ct);
        await EnsureCoordinationOwnerTokenColumnAsync(connection, ct);
    }

    private static async Task EnsureCoordinationOwnerTokenColumnAsync(
        SqliteConnection connection,
        CancellationToken ct)
    {
        var exists = false;
        await using (var inspect = connection.CreateCommand())
        {
            inspect.CommandText = "PRAGMA table_info(ha_leases);";
            await using var reader = await inspect.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (string.Equals(reader.GetString(1), "owner_token", StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            await using var migrate = connection.CreateCommand();
            migrate.CommandText = "ALTER TABLE ha_leases ADD COLUMN owner_token TEXT NOT NULL DEFAULT '';";
            await migrate.ExecuteNonQueryAsync(ct);
        }
    }

    private async Task UpdateLeadershipAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var requestedExpiry = now.AddSeconds(_options.LeaseDurationSeconds);

        await using var connection = OpenCoordinationConnection();
        await ExecuteNonQueryAsync(connection, "BEGIN IMMEDIATE;", ct);
        try
        {
            var current = await ReadLeaseAsync(connection, ct);
            var canAcquire = current is null
                || current.Value.LeaseExpiresAtUtc <= now
                || string.Equals(current.Value.OwnerToken, _ownerToken, StringComparison.Ordinal);

            string leader;
            DateTimeOffset expiry;
            long epoch;
            if (canAcquire)
            {
                leader = InstanceId;
                expiry = requestedExpiry;
                epoch = current is null
                    ? 1
                    : string.Equals(current.Value.OwnerToken, _ownerToken, StringComparison.Ordinal)
                        ? current.Value.Epoch
                        : current.Value.Epoch + 1;

                await using var upsert = connection.CreateCommand();
                upsert.CommandText = """
                    INSERT INTO ha_leases
                        (lease_name, leader_instance_id, owner_token, lease_expires_at_utc, epoch, updated_at_utc)
                    VALUES (@Name, @Leader, @OwnerToken, @Expires, @Epoch, @Now)
                    ON CONFLICT(lease_name) DO UPDATE SET
                        leader_instance_id = excluded.leader_instance_id,
                        owner_token = excluded.owner_token,
                        lease_expires_at_utc = excluded.lease_expires_at_utc,
                        epoch = excluded.epoch,
                        updated_at_utc = excluded.updated_at_utc;
                    """;
                upsert.Parameters.AddWithValue("@Name", LeaseName);
                upsert.Parameters.AddWithValue("@Leader", leader);
                upsert.Parameters.AddWithValue("@OwnerToken", _ownerToken);
                upsert.Parameters.AddWithValue("@Expires", ToIso(expiry));
                upsert.Parameters.AddWithValue("@Epoch", epoch);
                upsert.Parameters.AddWithValue("@Now", ToIso(now));
                await upsert.ExecuteNonQueryAsync(ct);
            }
            else
            {
                leader = current!.Value.LeaderInstanceId;
                expiry = current.Value.LeaseExpiresAtUtc;
                epoch = current.Value.Epoch;
            }

            var acquiredFromAnotherInstance = canAcquire
                && current is not null
                && !string.Equals(current.Value.OwnerToken, _ownerToken, StringComparison.Ordinal);

            await using (var heartbeat = connection.CreateCommand())
            {
                heartbeat.CommandText = """
                    INSERT INTO ha_heartbeats (instance_id, role, epoch, heartbeat_at_utc)
                    VALUES (@Instance, @Role, @Epoch, @Now)
                    ON CONFLICT(instance_id) DO UPDATE SET
                        role = excluded.role,
                        epoch = excluded.epoch,
                        heartbeat_at_utc = excluded.heartbeat_at_utc;
                    """;
                heartbeat.Parameters.AddWithValue("@Instance", InstanceId);
                heartbeat.Parameters.AddWithValue("@Role", canAcquire ? "Active" : "Passive");
                heartbeat.Parameters.AddWithValue("@Epoch", epoch);
                heartbeat.Parameters.AddWithValue("@Now", ToIso(now));
                await heartbeat.ExecuteNonQueryAsync(ct);
            }

            await ExecuteNonQueryAsync(connection, "COMMIT;", ct);

            // Apply the final snapshot published by the former active before this
            // process advertises leadership and starts its adapters. Without this
            // ordering, an election immediately before the passive replication tick
            // could publish an older local database over the shared replica.
            if (acquiredFromAnotherInstance
                && (_options.ReplicateDatabase || _options.ReplicateConfiguration))
            {
                await _replicationGate.WaitAsync(ct);
                ReplicaApplyStatus applyStatus;
                try
                {
                    applyStatus = await ApplyReplicaAsync(ct);
                }
                finally
                {
                    _replicationGate.Release();
                }
                if (_options.RequireReplicaForTakeover
                    && applyStatus is ReplicaApplyStatus.NotAvailable or ReplicaApplyStatus.Failed)
                {
                    await RelinquishAcquiredLeaseAsync(epoch, ct);
                    SetLeadership(false, null, epoch, now, now);
                    _logger.LogCritical(
                        "HA takeover refused: no verified replica generation could be applied (status={Status}).",
                        applyStatus);
                    return;
                }

                // A large database restore can outlive the lease. Re-read/renew the
                // coordination row before exposing leadership; if another instance
                // acquired it meanwhile this recursive pass will remain passive.
                await UpdateLeadershipAsync(ct);
                return;
            }

            SetLeadership(canAcquire, leader, epoch, expiry, now);
        }
        catch
        {
            try { await ExecuteNonQueryAsync(connection, "ROLLBACK;", CancellationToken.None); }
            catch { }
            throw;
        }
    }

    private async Task<bool> PublishReplicaAsync(CancellationToken ct)
    {
        string? temporarySnapshot = null;
        string? temporaryConfig = null;
        try
        {
            if (!IsLeader)
            {
                return false;
            }

            Directory.CreateDirectory(_options.ReplicationPath);
            var epoch = Epoch;
            var generation = Interlocked.Increment(ref _publishedGeneration);

            long bytes = 0;
            string snapshotName = string.Empty;
            string snapshotHash = string.Empty;
            if (_options.ReplicateDatabase)
            {
                snapshotName = $"edgegateway-replica-{epoch}-{generation}.db";
                temporarySnapshot = Path.Combine(
                    _options.ReplicationPath,
                    $".{snapshotName}.{InstanceId}.{Guid.NewGuid():N}.tmp");

                using var source = _database.CreateConnection();
                using (var checkpoint = source.CreateCommand())
                {
                    checkpoint.CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
                    await checkpoint.ExecuteNonQueryAsync(ct);
                }

                // Replica files are short-lived and rotated immediately. Pooling a
                // connection to one of these paths keeps the deleted inode open on
                // Linux, so every replication tick silently consumes another full
                // database image until the process restarts.
                await using (var destination = new SqliteConnection(
                    $"Data Source={temporarySnapshot};Mode=ReadWriteCreate;Pooling=False"))
                {
                    await destination.OpenAsync(ct);
                    source.BackupDatabase(destination);
                }

                bytes += new FileInfo(temporarySnapshot).Length;
                snapshotHash = await ComputeSha256Async(temporarySnapshot, ct);
            }

            string configName = string.Empty;
            string configHash = string.Empty;
            if (_options.ReplicateConfiguration)
            {
                var sourceConfig = RuntimeConfigStore.ResolvePath();
                if (File.Exists(sourceConfig))
                {
                    configName = $"config-replica-{epoch}-{generation}.json";
                    temporaryConfig = Path.Combine(
                        _options.ReplicationPath,
                        $".{configName}.{InstanceId}.{Guid.NewGuid():N}.tmp");
                    File.Copy(sourceConfig, temporaryConfig, overwrite: false);
                    bytes += new FileInfo(temporaryConfig).Length;
                    configHash = await ComputeSha256Async(temporaryConfig, ct);
                }
            }

            var committed = await CommitReplicaAsync(
                epoch,
                generation,
                bytes,
                snapshotName,
                snapshotHash,
                temporarySnapshot,
                configName,
                configHash,
                temporaryConfig,
                ct);
            if (!committed)
            {
                _logger.LogWarning(
                    "HA replica generation {Generation} discarded because leadership fencing failed.",
                    generation);
                return false;
            }

            temporarySnapshot = null;
            temporaryConfig = null;
            CleanupOldReplicaFiles(snapshotName, configName);

            lock (_stateLock)
            {
                _lastReplicationAtUtc = DateTimeOffset.UtcNow;
                _lastReplicatedBytes = bytes;
                _lastReplicationError = null;
            }
            return true;
        }
        catch (Exception ex)
        {
            RecordReplicationFailure(ex);
            return false;
        }
        finally
        {
            if (temporarySnapshot is not null) TryDelete(temporarySnapshot);
            if (temporaryConfig is not null) TryDelete(temporaryConfig);
        }
    }

    private async Task<ReplicaApplyStatus> ApplyReplicaAsync(CancellationToken ct)
    {
        try
        {
            var manifestPath = Path.Combine(_options.ReplicationPath, ManifestFileName);
            if (!File.Exists(manifestPath))
            {
                return ReplicaApplyStatus.NotAvailable;
            }

            var parts = (await File.ReadAllTextAsync(manifestPath, ct)).Split('|');
            if (parts.Length != 10
                || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var manifestEpoch)
                || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var generation))
            {
                throw new InvalidDataException("HA replica manifest is malformed.");
            }

            var appliedEpoch = Interlocked.Read(ref _appliedEpoch);
            var appliedGeneration = Interlocked.Read(ref _appliedGeneration);
            if (manifestEpoch < appliedEpoch
                || manifestEpoch == appliedEpoch && generation <= appliedGeneration)
            {
                return ReplicaApplyStatus.Current;
            }

            if (string.Equals(parts[4], _ownerToken, StringComparison.Ordinal))
            {
                return ReplicaApplyStatus.NotAvailable;
            }

            long bytes = 0;
            if (_options.ReplicateDatabase)
            {
                if (!TryResolveReplicaFile(parts[6], "edgegateway-replica-", ".db", out var snapshotPath)
                    || !File.Exists(snapshotPath)
                    || !await HasExpectedSha256Async(snapshotPath, parts[7], ct))
                {
                    throw new InvalidDataException("HA database replica is missing or failed SHA-256 validation.");
                }

                await using (var source = new SqliteConnection(
                    $"Data Source={snapshotPath};Mode=ReadOnly;Pooling=False"))
                {
                    await source.OpenAsync(ct);
                    using var destination = _database.CreateConnection();
                    source.BackupDatabase(destination);
                }

                // A replica may have been produced by the previous application
                // version. Restoring it happens after normal startup migrations,
                // so re-run the idempotent migrator before the node can advertise
                // readiness or execute alarm processing. Otherwise a valid older
                // snapshot can silently downgrade the local schema on takeover.
                await _databaseMigrator.MigrateAsync();
                await _reportingRepository.ReconcileSchemaAfterRestoreAsync(ct);
                bytes += new FileInfo(snapshotPath).Length;
            }

            if (_options.ReplicateConfiguration)
            {
                if (!string.IsNullOrWhiteSpace(parts[8]))
                {
                    if (!TryResolveReplicaFile(parts[8], "config-replica-", ".json", out var replicaConfig)
                        || !File.Exists(replicaConfig)
                        || !await HasExpectedSha256Async(replicaConfig, parts[9], ct))
                    {
                        throw new InvalidDataException("HA configuration replica is missing or failed SHA-256 validation.");
                    }

                    var json = await File.ReadAllTextAsync(replicaConfig, ct);
                    var replicated = JsonSerializer.Deserialize(json, EdgeJsonContext.Default.RuntimeConfig);
                    if (replicated is not null)
                    {
                        ApplyRuntimeConfig(_runtimeConfig, replicated);
                        RuntimeConfigStore.Save(replicated);
                    }
                    bytes += new FileInfo(replicaConfig).Length;
                }
            }

            Interlocked.Exchange(ref _appliedEpoch, manifestEpoch);
            Interlocked.Exchange(ref _appliedGeneration, generation);
            lock (_stateLock)
            {
                _lastReplicationAtUtc = DateTimeOffset.UtcNow;
                _lastReplicatedBytes = bytes;
                _lastReplicationError = null;
            }

            _logger.LogDebug("HA replica generation {Generation} applied ({Bytes} bytes).", generation, bytes);
            return ReplicaApplyStatus.Applied;
        }
        catch (Exception ex)
        {
            RecordReplicationFailure(ex);
            return ReplicaApplyStatus.Failed;
        }
    }

    private async Task<bool> CommitReplicaAsync(
        long expectedEpoch,
        long generation,
        long bytes,
        string snapshotName,
        string snapshotHash,
        string? temporarySnapshot,
        string configName,
        string configHash,
        string? temporaryConfig,
        CancellationToken ct)
    {
        await using var connection = OpenCoordinationConnection();
        await ExecuteNonQueryAsync(connection, "BEGIN IMMEDIATE;", ct);
        try
        {
            var lease = await ReadLeaseAsync(connection, ct);
            var now = DateTimeOffset.UtcNow;
            if (lease is null
                || !string.Equals(lease.Value.LeaderInstanceId, InstanceId, StringComparison.Ordinal)
                || !string.Equals(lease.Value.OwnerToken, _ownerToken, StringComparison.Ordinal)
                || lease.Value.Epoch != expectedEpoch
                || lease.Value.LeaseExpiresAtUtc <= now)
            {
                await ExecuteNonQueryAsync(connection, "ROLLBACK;", ct);
                return false;
            }

            if (temporarySnapshot is not null)
            {
                File.Move(
                    temporarySnapshot,
                    Path.Combine(_options.ReplicationPath, snapshotName),
                    overwrite: false);
            }
            if (temporaryConfig is not null)
            {
                File.Move(
                    temporaryConfig,
                    Path.Combine(_options.ReplicationPath, configName),
                    overwrite: false);
            }

            var manifestText = string.Join(
                "|",
                expectedEpoch.ToString(CultureInfo.InvariantCulture),
                generation.ToString(CultureInfo.InvariantCulture),
                ToIso(now),
                InstanceId,
                _ownerToken,
                bytes.ToString(CultureInfo.InvariantCulture),
                snapshotName,
                snapshotHash,
                configName,
                configHash);
            WriteTextAtomically(
                Path.Combine(_options.ReplicationPath, ManifestFileName),
                manifestText);
            await ExecuteNonQueryAsync(connection, "COMMIT;", ct);
            return true;
        }
        catch
        {
            try { await ExecuteNonQueryAsync(connection, "ROLLBACK;", CancellationToken.None); }
            catch { }
            throw;
        }
    }

    private void SetLeadership(
        bool isLeader,
        string? leaderInstanceId,
        long epoch,
        DateTimeOffset expiry,
        DateTimeOffset heartbeat)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _isReady && _isLeader != isLeader;
            _isReady = true;
            _isLeader = isLeader;
            _leaderInstanceId = leaderInstanceId;
            _epoch = epoch;
            _leaseExpiresAtUtc = expiry;
            _lastHeartbeatAtUtc = heartbeat;
            if (changed || _lastRoleChangeAtUtc is null)
            {
                _lastRoleChangeAtUtc = heartbeat;
            }
        }

        _ready.TrySetResult();
        if (changed)
        {
            _logger.LogWarning(
                "HA role changed: {InstanceId} is now {Role}; leader={Leader}, epoch={Epoch}.",
                InstanceId, isLeader ? "ACTIVE" : "PASSIVE", leaderInstanceId, epoch);
        }
    }

    private async Task RelinquishAcquiredLeaseAsync(long expectedEpoch, CancellationToken ct)
    {
        try
        {
            await using var connection = OpenCoordinationConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE ha_leases
                SET lease_expires_at_utc = @Now, updated_at_utc = @Now
                WHERE lease_name = @Name
                  AND owner_token = @OwnerToken
                  AND epoch = @Epoch;
                """;
            command.Parameters.AddWithValue("@Now", ToIso(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("@Name", LeaseName);
            command.Parameters.AddWithValue("@OwnerToken", _ownerToken);
            command.Parameters.AddWithValue("@Epoch", expectedEpoch);
            await command.ExecuteNonQueryAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed takeover lease could not be relinquished immediately.");
        }
    }

    private void HandleCoordinatorFailure(Exception ex)
    {
        var now = DateTimeOffset.UtcNow;
        bool demoted = false;
        lock (_stateLock)
        {
            // Koordinasyon kaybolduğunda yalnızca daha önce alınmış yerel lease
            // süresince lider kal. Süre bitince fail-closed davranarak alarm/SMTP
            // yan etkilerini durdur; ağ bölünmesinde çift lider riskini azaltır.
            if (_isLeader && (_leaseExpiresAtUtc is null || _leaseExpiresAtUtc <= now))
            {
                _isLeader = false;
                _leaderInstanceId = null;
                _lastRoleChangeAtUtc = now;
                demoted = true;
            }
        }

        _logger.LogError(ex, "HA coordination failed{Demotion}.", demoted ? "; instance demoted to PASSIVE" : string.Empty);
    }

    private void RecordReplicationFailure(Exception ex)
    {
        lock (_stateLock)
        {
            _lastReplicationError = ex.Message;
        }
        _logger.LogError(ex, "HA database/configuration replication failed.");
    }

    private async Task<LeaseRecord?> ReadLeaseAsync(SqliteConnection connection, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT leader_instance_id, owner_token, lease_expires_at_utc, epoch
            FROM ha_leases
            WHERE lease_name = @Name;
            """;
        command.Parameters.AddWithValue("@Name", LeaseName);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new LeaseRecord(
            reader.GetString(0),
            reader.GetString(1),
            DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            reader.GetInt64(3));
    }

    private SqliteConnection OpenCoordinationConnection()
    {
        var connection = new SqliteConnection(
            $"Data Source={_options.CoordinationPath};Mode=ReadWriteCreate;Cache=Shared;Pooling=False");
        connection.Open();
        return connection;
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task ReleaseLeaseBestEffortAsync()
    {
        if (!_options.Enabled || !IsLeader)
        {
            return;
        }

        try
        {
            await using var connection = OpenCoordinationConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                UPDATE ha_leases
                SET lease_expires_at_utc = @Now, updated_at_utc = @Now
                WHERE lease_name = @Name
                  AND leader_instance_id = @Instance
                  AND owner_token = @OwnerToken;
                """;
            command.Parameters.AddWithValue("@Now", ToIso(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("@Name", LeaseName);
            command.Parameters.AddWithValue("@Instance", InstanceId);
            command.Parameters.AddWithValue("@OwnerToken", _ownerToken);
            await command.ExecuteNonQueryAsync();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "HA lease could not be released during shutdown.");
        }
    }

    private static void ApplyRuntimeConfig(RuntimeConfig target, RuntimeConfig source)
    {
        target.Deadband = source.Deadband;
        target.DemoMode = source.DemoMode;
        target.MqttHost = source.MqttHost;
        target.MqttPort = source.MqttPort;
        target.MqttTopic = source.MqttTopic;
        target.MqttClientId = source.MqttClientId;
        target.MqttUsername = source.MqttUsername;
        target.MqttPassword = source.MqttPassword;
        target.PurgeCheckInterval = source.PurgeCheckInterval;
        target.PurgeDiskPath = source.PurgeDiskPath;
        target.PurgeMaxAgeDays = source.PurgeMaxAgeDays;
        target.ModbusHost = source.ModbusHost;
        target.ModbusPort = source.ModbusPort;
        target.ModbusUnitId = source.ModbusUnitId;
        target.ModbusPollIntervalMs = source.ModbusPollIntervalMs;
        target.ModbusEnabled = source.ModbusEnabled;
        target.OpcUaEndpoint = source.OpcUaEndpoint;
        target.OpcUaSecurityPolicy = source.OpcUaSecurityPolicy;
        target.OpcUaAuthMode = source.OpcUaAuthMode;
        target.EnableWorkOrderApproval = source.EnableWorkOrderApproval;
        target.ApprovalStructure = source.ApprovalStructure;
        target.ApprovalRoles = source.ApprovalRoles;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 128 * 1024,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash);
    }

    private static async Task<bool> HasExpectedSha256Async(
        string path,
        string expectedHex,
        CancellationToken ct)
    {
        try
        {
            if (expectedHex.Length != 64)
            {
                return false;
            }

            var expected = Convert.FromHexString(expectedHex);
            var actual = Convert.FromHexString(await ComputeSha256Async(path, ct));
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private bool TryResolveReplicaFile(
        string fileName,
        string requiredPrefix,
        string requiredExtension,
        out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(fileName)
            || !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal)
            || !fileName.StartsWith(requiredPrefix, StringComparison.Ordinal)
            || !fileName.EndsWith(requiredExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var root = Path.GetFullPath(_options.ReplicationPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, fileName));
        if (!candidate.StartsWith(
                root,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    private void CleanupOldReplicaFiles(string currentSnapshot, string currentConfig)
    {
        CleanupPattern("edgegateway-replica-*.db", currentSnapshot);
        CleanupPattern("config-replica-*.json", currentConfig);

        void CleanupPattern(string pattern, string current)
        {
            try
            {
                var stale = Directory.EnumerateFiles(_options.ReplicationPath, pattern)
                    .Where(path => !string.Equals(
                        Path.GetFileName(path), current, StringComparison.Ordinal))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Skip(2)
                    .ToList();
                foreach (var path in stale)
                {
                    TryDelete(path);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Old HA replica files could not be cleaned up.");
            }
        }
    }

    private static void WriteTextAtomically(string destination, string content)
    {
        var temp = destination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    private static string ToIso(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static HaOptions Normalize(HaOptions options)
    {
        options.InstanceId = string.IsNullOrWhiteSpace(options.InstanceId)
            ? Environment.GetEnvironmentVariable("HOSTNAME")
                ?? Environment.MachineName
            : options.InstanceId.Trim();
        options.HeartbeatIntervalSeconds = Math.Clamp(options.HeartbeatIntervalSeconds, 1, 30);
        options.LeaseDurationSeconds = Math.Clamp(
            options.LeaseDurationSeconds,
            options.HeartbeatIntervalSeconds * 3,
            60);
        options.ReplicationIntervalSeconds = Math.Clamp(options.ReplicationIntervalSeconds, 1, 300);
        options.CoordinationPath = Path.GetFullPath(options.CoordinationPath);
        options.ReplicationPath = Path.GetFullPath(options.ReplicationPath);
        return options;
    }

    private readonly record struct LeaseRecord(
        string LeaderInstanceId,
        string OwnerToken,
        DateTimeOffset LeaseExpiresAtUtc,
        long Epoch);

    private enum ReplicaApplyStatus
    {
        NotAvailable,
        Current,
        Applied,
        Failed,
    }
}
