using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Owns persistent and live protocol-adapter lifecycle. Mutating operations are
/// serialized and use rollback semantics so repository state and the live registry
/// cannot silently diverge after a failed create/update/delete operation.
/// </summary>
public sealed class AdapterManager
{
    private readonly IAdapterInstanceRepository _repo;
    private readonly AdapterInstanceFactory _factory;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly IngestionWorker _ingestion;
    private readonly AdapterTagSynchronizer _synchronizer;
    private readonly RuntimeConfig _config;
    private readonly ILogger<AdapterManager> _logger;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    public AdapterManager(
        IAdapterInstanceRepository repo,
        AdapterInstanceFactory factory,
        ProtocolAdapterRegistry registry,
        IngestionWorker ingestion,
        AdapterTagSynchronizer synchronizer,
        RuntimeConfig config,
        ILogger<AdapterManager> logger)
    {
        _repo = repo;
        _factory = factory;
        _registry = registry;
        _ingestion = ingestion;
        _synchronizer = synchronizer;
        _config = config;
        _logger = logger;
    }

    public async Task StartAllAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await StartAllCoreAsync(ct);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task ReloadAndStartAllAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await StopAllCoreAsync(ct);
            await StartAllCoreAsync(ct);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAllAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await StopAllCoreAsync(ct);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StartAllCoreAsync(CancellationToken ct)
    {
        if (await _repo.CountAsync(ct) == 0)
        {
            await SeedDefaultsAsync(ct);
        }

        var records = await _repo.GetAllAsync(ct);
        foreach (var record in records)
        {
            try
            {
                _registry.Register(BuildEntry(record));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Adaptör örneği '{Id}' kaydedilemedi.", record.Id);
            }
        }

        try
        {
            await _synchronizer.SynchronizeAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Açılışta etiket senkronizasyonu başarısız.");
        }

        await Task.WhenAll(
            _registry.GetAll()
                .Where(entry => entry.Configuration.AutoStart)
                .Select(entry => StartWithRetryAsync(entry.Configuration.InstanceName, ct)));
    }

    private async Task StopAllCoreAsync(CancellationToken ct)
    {
        foreach (var entry in _registry.GetAll())
        {
            ct.ThrowIfCancellationRequested();
            await _registry.RemoveAsync(entry.Configuration.InstanceName, ct);
        }
    }

    private async Task SeedDefaultsAsync(CancellationToken ct)
    {
        var (opcHost, opcPort) = ParseOpcUaEndpoint(_config.OpcUaEndpoint);
        var defaults = new[]
        {
            new AdapterInstanceRecord
            {
                Id = AdapterTypeKey.Instances.OpcUa,
                Name = "OPC UA — Primary PLC",
                Protocol = "OpcUa",
                Host = opcHost,
                Port = opcPort,
                PollingIntervalMs = 500,
                Enabled = true,
                SecurityPolicy = string.IsNullOrWhiteSpace(_config.OpcUaSecurityPolicy) ? "None" : _config.OpcUaSecurityPolicy,
                AuthMode = string.IsNullOrWhiteSpace(_config.OpcUaAuthMode) ? "Anonymous" : _config.OpcUaAuthMode,
            },
            new AdapterInstanceRecord
            {
                Id = AdapterTypeKey.Instances.Modbus,
                Name = "Modbus TCP — Primary Device",
                Protocol = "ModbusTcp",
                Host = _config.ModbusHost,
                Port = _config.ModbusPort,
                SlaveId = _config.ModbusUnitId,
                PollingIntervalMs = _config.ModbusPollIntervalMs,
                Enabled = _config.ModbusEnabled,
            },
            new AdapterInstanceRecord
            {
                Id = AdapterTypeKey.Instances.Mqtt,
                Name = "MQTT — Primary Broker",
                Protocol = "Mqtt",
                Host = _config.MqttHost,
                Port = _config.MqttPort,
                TopicFilter = _config.MqttTopic,
                Enabled = true,
            },
        };

        foreach (var item in defaults)
        {
            await _repo.UpsertAsync(item, ct);
        }
    }

    public async Task<List<AdapterInstanceStatus>> ListWithHealthAsync(CancellationToken ct)
    {
        var records = await _repo.GetAllAsync(ct);
        return records.Select(record =>
        {
            var entry = _registry.Get(record.Id);
            return new AdapterInstanceStatus
            {
                Instance = record,
                Health = entry?.Adapter.Health.ToString() ?? "Stopped",
                SubscribedTags = entry?.Configuration.Tags?.Count ?? 0,
                SuccessfulReadCount = entry?.Adapter.SuccessfulReadCount ?? 0,
                FailedReadCount = entry?.Adapter.FailedReadCount ?? 0,
                LastSuccessfulRead = entry?.Adapter.LastSuccessfulRead,
                OutageCount = (entry?.Adapter as IAdapterOutageDiagnostics)?.OutageDiagnostics.OutageCount ?? 0,
                RetryAttemptCount = (entry?.Adapter as IAdapterOutageDiagnostics)?.OutageDiagnostics.AttemptCount ?? 0,
                LastError = (entry?.Adapter as IAdapterOutageDiagnostics)?.OutageDiagnostics.LastError,
                LastFailureAt = (entry?.Adapter as IAdapterOutageDiagnostics)?.OutageDiagnostics.LastFailureAt,
                LastTransitionAt = (entry?.Adapter as IAdapterOutageDiagnostics)?.OutageDiagnostics.LastTransitionAt,
            };
        }).ToList();
    }

    public async Task<AdapterInstanceRecord> CreateAsync(AdapterInstanceRecord record, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            record.CreatedAt = DateTimeOffset.UtcNow;
            var entry = BuildEntry(record); // Validate/build before persistent mutation.
            var persisted = false;
            var registered = false;

            try
            {
                await _repo.UpsertAsync(record, ct);
                persisted = true;

                _registry.Register(entry);
                registered = true;

                await _synchronizer.SynchronizeAsync(ct);
                if (record.Enabled)
                {
                    await StartOnceAsync(record.Id, ct);
                }

                _logger.LogInformation("Adaptör örneği oluşturuldu: {Id} ({Protocol} {Host}:{Port})",
                    record.Id, record.Protocol, record.Host, record.Port);
                return record;
            }
            catch
            {
                await RollbackCreateAsync(record.Id, entry, persisted, registered);
                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<AdapterInstanceRecord?> UpdateAsync(string id, AdapterInstanceRecord patch, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            var existing = await _repo.GetByIdAsync(id, ct);
            if (existing is null)
            {
                return null;
            }

            patch.Id = id;
            patch.CreatedAt = existing.CreatedAt;
            var replacement = BuildEntry(patch); // Validate before stopping the healthy adapter.

            try
            {
                await _registry.RemoveAsync(id, ct);
                await _repo.UpsertAsync(patch, ct);
                _registry.Register(replacement);
                await _synchronizer.SynchronizeAsync(ct);
                if (patch.Enabled)
                {
                    await StartOnceAsync(id, ct);
                }

                _logger.LogInformation("Adaptör örneği güncellendi: {Id}", id);
                return patch;
            }
            catch (Exception updateError)
            {
                var rollbackError = await RestorePreviousAsync(existing);
                if (rollbackError is not null)
                {
                    _logger.LogCritical(rollbackError,
                        "Adaptör '{Id}' update rollback başarısız; repository/live registry tutarlılığı belirsiz.", id);
                    throw new AggregateException(
                        $"Adapter update failed and rollback also failed for '{id}'.",
                        updateError,
                        rollbackError);
                }

                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            var existing = await _repo.GetByIdAsync(id, ct);
            if (existing is null)
            {
                return false;
            }

            await _registry.RemoveAsync(id, ct);
            try
            {
                var deleted = await _repo.DeleteAsync(id, ct);
                if (!deleted)
                {
                    var rollbackError = await RestorePreviousAsync(existing);
                    if (rollbackError is not null)
                    {
                        throw new InvalidOperationException(
                            $"Adapter '{id}' was not deleted and live-state rollback failed.", rollbackError);
                    }
                    return false;
                }

                await _synchronizer.SynchronizeAsync(ct);
                _logger.LogInformation("Adaptör örneği silindi: {Id}", id);
                return true;
            }
            catch (Exception deleteError)
            {
                var rollbackError = await RestorePreviousAsync(existing);
                if (rollbackError is not null)
                {
                    throw new AggregateException(
                        $"Adapter delete failed and rollback also failed for '{id}'.",
                        deleteError,
                        rollbackError);
                }
                throw;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<string?> ReconnectAsync(string id, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            var entry = _registry.Get(id);
            if (entry is null)
            {
                return null;
            }

            await entry.Adapter.ReconnectAsync(ct);
            return entry.Adapter.Health.ToString();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private RegisteredAdapter BuildEntry(AdapterInstanceRecord record)
    {
        var adapter = _factory.Build(record);
        return new RegisteredAdapter(adapter, adapter.Configuration);
    }

    private async Task StartOnceAsync(string instanceName, CancellationToken ct)
    {
        if (!await _registry.StartAsync(instanceName, _ingestion.Writer, ct))
        {
            throw new InvalidOperationException($"Adapter '{instanceName}' disappeared before it could be started.");
        }
    }

    private async Task RollbackCreateAsync(
        string id,
        RegisteredAdapter entry,
        bool persisted,
        bool registered)
    {
        try
        {
            if (registered)
            {
                await _registry.RemoveAsync(id, CancellationToken.None);
            }
            else
            {
                await entry.Adapter.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Yeni adaptör '{Id}' live-state rollback sırasında temizlenemedi.", id);
        }

        if (persisted)
        {
            try
            {
                await _repo.DeleteAsync(id, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogCritical(ex, "Yeni adaptör '{Id}' repository rollback sırasında silinemedi.", id);
            }
        }

        try
        {
            await _synchronizer.SynchronizeAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Create rollback sonrası tag senkronizasyonu başarısız: {Id}", id);
        }
    }

    private async Task<Exception?> RestorePreviousAsync(AdapterInstanceRecord previous)
    {
        try
        {
            await _registry.RemoveAsync(previous.Id, CancellationToken.None);
            await _repo.UpsertAsync(previous, CancellationToken.None);
            _registry.Register(BuildEntry(previous));
            await _synchronizer.SynchronizeAsync(CancellationToken.None);
            if (previous.Enabled)
            {
                await StartOnceAsync(previous.Id, CancellationToken.None);
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private async Task StartWithRetryAsync(string instanceName, CancellationToken ct)
    {
        const int initialDelayMs = 2000;
        const int maxDelayMs = 60000;
        var delay = initialDelayMs;
        var attempt = 0;
        var failureState = new RetryFailureState();

        while (!ct.IsCancellationRequested)
        {
            try
            {
                attempt++;
                if (await _registry.StartAsync(instanceName, _ingestion.Writer, ct))
                {
                    if (failureState.EnterHealthy())
                        _logger.LogInformation("Adaptör '{Name}' bağlantısı yeniden sağlandı ({Attempt}. deneme).", instanceName, attempt);
                    return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (failureState.EnterFailure())
                    _logger.LogWarning("Adaptör '{Name}' kullanılamıyor; arka planda yeniden denenecek. Son hata: {Error}", instanceName, ex.Message);
                else
                    _logger.LogDebug("Adaptör '{Name}' hâlâ kullanılamıyor (deneme {Attempt}, sonraki {Delay}ms).", instanceName, attempt, delay);
            }

            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = (int)Math.Min(delay * 2.0, maxDelayMs);
        }
    }

    private static (string Host, int Port) ParseOpcUaEndpoint(string endpoint)
    {
        try
        {
            var uri = new Uri(endpoint);
            return (uri.Host, uri.Port > 0 ? uri.Port : 4840);
        }
        catch
        {
            return (endpoint, 4840);
        }
    }
}

public sealed class AdapterInstanceStatus
{
    public AdapterInstanceRecord Instance { get; set; } = new();
    public string Health { get; set; } = "Stopped";
    public int SubscribedTags { get; set; }
    public long SuccessfulReadCount { get; set; }
    public long FailedReadCount { get; set; }
    public DateTime? LastSuccessfulRead { get; set; }
    public long OutageCount { get; set; }
    public long RetryAttemptCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastFailureAt { get; set; }
    public DateTimeOffset? LastTransitionAt { get; set; }
}
