using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Api;

/// <summary>Operasyon ekranı ve Prometheus için tek, tutarlı tanılama örneği üretir.</summary>
public sealed class DiagnosticsService
{
    private readonly IngestionWorker _ingestion;
    private readonly ProtocolAdapterRegistry _adapters;
    private readonly SystemDiagnosticsSampler _process;
    private readonly HubConnectionCounter _connections;
    private readonly ISqliteConnectionFactory _database;
    private readonly string? _databasePath;
    private readonly IGatewayLeadership _leadership;
    private readonly object _databaseCountLock = new();
    private DateTimeOffset _lastCountAttemptUtc = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastSuccessfulCountQueryUtc;
    private long _cachedSensorRows;
    private long _cachedActiveAlarms;
    private string? _lastCountQueryError;

    public DiagnosticsService(
        IngestionWorker ingestion,
        ProtocolAdapterRegistry adapters,
        SystemDiagnosticsSampler process,
        HubConnectionCounter connections,
        ISqliteConnectionFactory database,
        IOptions<SqliteOptions> sqliteOptions,
        IGatewayLeadership leadership)
    {
        _ingestion = ingestion;
        _adapters = adapters;
        _process = process;
        _connections = connections;
        _database = database;
        _leadership = leadership;
        _databasePath = ResolveDatabasePath(sqliteOptions.Value.ConnectionString);
    }

    public DiagnosticsSnapshot Capture()
    {
        var process = _process.Sample();
        var (mainBytes, walBytes, sharedMemoryBytes) = GetDatabaseFileSizes(_databasePath);
        var counts = GetDatabaseCounts();

        return new DiagnosticsSnapshot
        {
            CollectedAtUtc = DateTimeOffset.UtcNow,
            Uptime = GatewayRuntime.Uptime.ToString(@"dd\.hh\:mm\:ss", CultureInfo.InvariantCulture),
            Queue = new QueueDiagnostics
            {
                Depth = _ingestion.PendingCount,
                Capacity = _ingestion.Capacity,
                UtilizationPercent = _ingestion.Capacity > 0
                    ? Math.Round(_ingestion.PendingCount / (double)_ingestion.Capacity * 100d, 2)
                    : 0,
                TotalProcessed = _ingestion.TotalProcessed,
                IngestionRatePerSecond = _ingestion.IngestRatePerSecond,
            },
            Database = new DatabaseDiagnostics
            {
                Path = _databasePath ?? "in-memory",
                MainFileBytes = mainBytes,
                WalFileBytes = walBytes,
                SharedMemoryFileBytes = sharedMemoryBytes,
                TotalFileBytes = mainBytes + walBytes + sharedMemoryBytes,
                SensorDataRows = counts.SensorRows,
                CountQueryHealthy = counts.Healthy,
                LastSuccessfulCountQueryUtc = counts.LastSuccessUtc,
                CountQueryError = counts.Error,
            },
            Process = new ProcessDiagnostics
            {
                CpuUsagePercent = process.CpuUsagePercent,
                WorkingSetBytes = process.WorkingSetBytes,
                ManagedMemoryBytes = process.ManagedMemoryBytes,
                ThreadCount = process.ThreadCount,
                Gen2Collections = process.Gen2Collections,
            },
            SignalR = new SignalRDiagnostics { ActiveClients = _connections.Current },
            ActiveAlarmCount = counts.ActiveAlarms,
            Adapters = _adapters.GetAll()
                .Select(entry => new AdapterDiagnostic
                {
                    InstanceName = entry.Adapter.InstanceName,
                    AdapterType = entry.Adapter.AdapterType,
                    Health = entry.Adapter.Health.ToString(),
                    Connected = entry.Adapter.Health == AdapterHealth.Healthy,
                    SuccessfulReadCount = entry.Adapter.SuccessfulReadCount,
                    FailedReadCount = entry.Adapter.FailedReadCount,
                    LastSuccessfulReadUtc = entry.Adapter.LastSuccessfulRead,
                })
                .OrderBy(item => item.InstanceName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            HighAvailability = new HighAvailabilityDiagnostics
            {
                Enabled = _leadership.IsEnabled,
                Ready = _leadership.IsReady,
                IsLeader = _leadership.IsLeader,
                Role = _leadership.IsLeader ? "Active" : "Passive",
                InstanceId = _leadership.InstanceId,
                LeaderInstanceId = _leadership.LeaderInstanceId,
                Epoch = _leadership.Epoch,
                LeaseExpiresAtUtc = _leadership.LeaseExpiresAtUtc,
                LastHeartbeatAtUtc = _leadership.LastHeartbeatAtUtc,
                LastRoleChangeAtUtc = _leadership.LastRoleChangeAtUtc,
                LastReplicationAtUtc = _leadership.LastReplicationAtUtc,
                LastReplicatedBytes = _leadership.LastReplicatedBytes,
                LastReplicationError = _leadership.LastReplicationError,
            },
        };
    }

    private DatabaseCounts GetDatabaseCounts()
    {
        lock (_databaseCountLock)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _lastCountAttemptUtc < TimeSpan.FromSeconds(5))
            {
                return CurrentCounts();
            }

            _lastCountAttemptUtc = now;
            try
            {
                using var connection = _database.CreateConnection();
                using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT
                        (SELECT COUNT(*) FROM SensorData),
                        (SELECT COUNT(*) FROM AlarmInstances WHERE State IN ('Active', 'Acknowledged')) +
                        (SELECT COUNT(*) FROM alarm_events
                           WHERE state IN ('ActiveUnack', 'ActiveAck')
                             AND (shelved_until IS NULL OR shelved_until <= @Now));
                    """;
                command.Parameters.AddWithValue("@Now", now.ToString("O", CultureInfo.InvariantCulture));
                using var reader = command.ExecuteReader();
                if (!reader.Read())
                {
                    throw new InvalidOperationException("Diagnostics count query returned no row.");
                }

                _cachedSensorRows = reader.GetInt64(0);
                _cachedActiveAlarms = reader.GetInt64(1);
                _lastSuccessfulCountQueryUtc = now;
                _lastCountQueryError = null;
            }
            catch (Exception ex)
            {
                // Preserve the last known values and expose staleness explicitly;
                // never turn a scrape failure into a misleading zero alarm count.
                _lastCountQueryError = ex.Message;
            }

            return CurrentCounts();
        }

        DatabaseCounts CurrentCounts() => new(
            _cachedSensorRows,
            _cachedActiveAlarms,
            _lastCountQueryError is null && _lastSuccessfulCountQueryUtc is not null,
            _lastSuccessfulCountQueryUtc,
            _lastCountQueryError);
    }

    private static (long Main, long Wal, long SharedMemory) GetDatabaseFileSizes(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (0, 0, 0);
        }

        return (SafeLength(path), SafeLength(path + "-wal"), SafeLength(path + "-shm"));
    }

    private static long SafeLength(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
        catch { return 0; }
    }

    private static string? ResolveDatabasePath(string connectionString)
    {
        try
        {
            var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
            if (string.IsNullOrWhiteSpace(dataSource)
                || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
                || dataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return Path.GetFullPath(dataSource);
        }
        catch
        {
            return null;
        }
    }

    private readonly record struct DatabaseCounts(
        long SensorRows,
        long ActiveAlarms,
        bool Healthy,
        DateTimeOffset? LastSuccessUtc,
        string? Error);
}

public sealed class DiagnosticsSnapshot
{
    public DateTimeOffset CollectedAtUtc { get; set; }
    public string Uptime { get; set; } = string.Empty;
    public QueueDiagnostics Queue { get; set; } = new();
    public DatabaseDiagnostics Database { get; set; } = new();
    public ProcessDiagnostics Process { get; set; } = new();
    public SignalRDiagnostics SignalR { get; set; } = new();
    public long ActiveAlarmCount { get; set; }
    public List<AdapterDiagnostic> Adapters { get; set; } = new();
    public HighAvailabilityDiagnostics HighAvailability { get; set; } = new();
}

public sealed class QueueDiagnostics
{
    public long Depth { get; set; }
    public int Capacity { get; set; }
    public double UtilizationPercent { get; set; }
    public long TotalProcessed { get; set; }
    public double IngestionRatePerSecond { get; set; }
}

public sealed class DatabaseDiagnostics
{
    public string Path { get; set; } = string.Empty;
    public long MainFileBytes { get; set; }
    public long WalFileBytes { get; set; }
    public long SharedMemoryFileBytes { get; set; }
    public long TotalFileBytes { get; set; }
    public long SensorDataRows { get; set; }
    public bool CountQueryHealthy { get; set; }
    public DateTimeOffset? LastSuccessfulCountQueryUtc { get; set; }
    public string? CountQueryError { get; set; }
}

public sealed class ProcessDiagnostics
{
    public double CpuUsagePercent { get; set; }
    public long WorkingSetBytes { get; set; }
    public long ManagedMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public int Gen2Collections { get; set; }
}

public sealed class SignalRDiagnostics
{
    public int ActiveClients { get; set; }
}

public sealed class AdapterDiagnostic
{
    public string InstanceName { get; set; } = string.Empty;
    public string AdapterType { get; set; } = string.Empty;
    public string Health { get; set; } = string.Empty;
    public bool Connected { get; set; }
    public long SuccessfulReadCount { get; set; }
    public long FailedReadCount { get; set; }
    public DateTime? LastSuccessfulReadUtc { get; set; }
}

public sealed class HighAvailabilityDiagnostics
{
    public bool Enabled { get; set; }
    public bool Ready { get; set; }
    public bool IsLeader { get; set; }
    public string Role { get; set; } = string.Empty;
    public string InstanceId { get; set; } = string.Empty;
    public string? LeaderInstanceId { get; set; }
    public long Epoch { get; set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; set; }
    public DateTimeOffset? LastHeartbeatAtUtc { get; set; }
    public DateTimeOffset? LastRoleChangeAtUtc { get; set; }
    public DateTimeOffset? LastReplicationAtUtc { get; set; }
    public long LastReplicatedBytes { get; set; }
    public string? LastReplicationError { get; set; }
}
