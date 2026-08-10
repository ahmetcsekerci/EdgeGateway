using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Çok-cihazlı adaptör yaşam döngüsü yöneticisi. Kalıcı
/// <see cref="AdapterInstanceRecord"/> tanımlarından N adaptör örneğini kurar,
/// başlatır, günceller ve siler. Önceki 3 hardcoded singleton'ın yerini alır.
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

    // ─────────────────────────── açılış

    /// <summary>
    /// Depoyu ilk açılışta varsayılan 3 örnekle tohumlar, tüm etkin örnekleri
    /// kayıt defterine kaydeder, etiketleri dağıtır ve autostart olanları başlatır.
    /// </summary>
    public async Task StartAllAsync(CancellationToken ct)
    {
        if (await _repo.CountAsync(ct) == 0)
        {
            await SeedDefaultsAsync(ct);
        }

        var records = await _repo.GetAllAsync(ct);
        foreach (var r in records)
        {
            RegisterFromRecord(r);
        }

        _logger.LogInformation(
            "{Count} adaptör örneği yüklendi: {Ids}",
            records.Count, string.Join(", ", records.Select(r => r.Id)));

        // Etiketleri adaptörlere dağıt (abonelik setlerini kur).
        try { await _synchronizer.SynchronizeAsync(ct); }
        catch (Exception ex) { _logger.LogError(ex, "Açılışta etiket senkronizasyonu başarısız."); }

        // Autostart örneklerini başlat (üstel geri çekilmeyle, ağ geçidini çökertmeden).
        var startTasks = _registry.GetAll()
            .Where(e => e.Configuration.AutoStart)
            .Select(e => StartWithRetryAsync(e.Configuration.InstanceName, ct))
            .ToList();
        await Task.WhenAll(startTasks);
    }

    /// <summary>
    /// Stops and disposes every current adapter, then rebuilds the registry from
    /// the replicated configuration. Used when a passive instance becomes active.
    /// </summary>
    public async Task ReloadAndStartAllAsync(CancellationToken ct)
    {
        await StopAllAsync(ct);
        await StartAllAsync(ct);
    }

    /// <summary>Stops and removes all protocol adapters from the live registry.</summary>
    public async Task StopAllAsync(CancellationToken ct)
    {
        foreach (var entry in _registry.GetAll())
        {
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
                Id = AdapterTypeKey.Instances.OpcUa, Name = "OPC UA — Primary PLC",
                Protocol = "OpcUa", Host = opcHost, Port = opcPort,
                PollingIntervalMs = 500, Enabled = true,
                SecurityPolicy = string.IsNullOrWhiteSpace(_config.OpcUaSecurityPolicy) ? "None" : _config.OpcUaSecurityPolicy,
                AuthMode = string.IsNullOrWhiteSpace(_config.OpcUaAuthMode) ? "Anonymous" : _config.OpcUaAuthMode,
            },
            new AdapterInstanceRecord
            {
                Id = AdapterTypeKey.Instances.Modbus, Name = "Modbus TCP — Primary Device",
                Protocol = "ModbusTcp", Host = _config.ModbusHost, Port = _config.ModbusPort,
                SlaveId = _config.ModbusUnitId, PollingIntervalMs = _config.ModbusPollIntervalMs,
                Enabled = _config.ModbusEnabled,
            },
            new AdapterInstanceRecord
            {
                Id = AdapterTypeKey.Instances.Mqtt, Name = "MQTT — Primary Broker",
                Protocol = "Mqtt", Host = _config.MqttHost, Port = _config.MqttPort,
                TopicFilter = _config.MqttTopic, Enabled = true,
            },
        };

        foreach (var d in defaults)
        {
            await _repo.UpsertAsync(d, ct);
        }
        _logger.LogInformation("adapter_instances tablosu 3 varsayılan örnekle tohumlandı.");
    }

    // ─────────────────────────── CRUD

    /// <summary>Depodan tüm örnekleri, kayıt defterindeki canlı sağlıkla birleştirerek döndürür.</summary>
    public async Task<List<AdapterInstanceStatus>> ListWithHealthAsync(CancellationToken ct)
    {
        var records = await _repo.GetAllAsync(ct);
        return records.Select(r =>
        {
            var entry = _registry.Get(r.Id);
            var tagCount = entry?.Configuration.Tags?.Count ?? 0;
            return new AdapterInstanceStatus
            {
                Instance = r,
                Health = entry?.Adapter.Health.ToString() ?? "Stopped",
                SubscribedTags = tagCount,
                SuccessfulReadCount = entry?.Adapter.SuccessfulReadCount ?? 0,
                FailedReadCount = entry?.Adapter.FailedReadCount ?? 0,
                LastSuccessfulRead = entry?.Adapter.LastSuccessfulRead,
            };
        }).ToList();
    }

    public async Task<AdapterInstanceRecord> CreateAsync(AdapterInstanceRecord r, CancellationToken ct)
    {
        r.CreatedAt = DateTimeOffset.UtcNow;
        await _repo.UpsertAsync(r, ct);
        RegisterFromRecord(r);
        await _synchronizer.SynchronizeAsync(ct);

        if (r.Enabled)
        {
            _ = StartWithRetryAsync(r.Id, CancellationToken.None);
        }

        _logger.LogInformation("Adaptör örneği oluşturuldu: {Id} ({Protocol} {Host}:{Port})",
            r.Id, r.Protocol, r.Host, r.Port);
        return r;
    }

    public async Task<AdapterInstanceRecord?> UpdateAsync(string id, AdapterInstanceRecord patch, CancellationToken ct)
    {
        var existing = await _repo.GetByIdAsync(id, ct);
        if (existing is null) return null;

        // Kimlik ve oluşturma zamanı korunur; diğer alanlar güncellenir.
        patch.Id = id;
        patch.CreatedAt = existing.CreatedAt;
        await _repo.UpsertAsync(patch, ct);

        // Çalışan adaptörü kaldırıp yeni parametrelerle yeniden kur.
        await _registry.RemoveAsync(id, ct);
        RegisterFromRecord(patch);
        await _synchronizer.SynchronizeAsync(ct);
        if (patch.Enabled)
        {
            _ = StartWithRetryAsync(id, CancellationToken.None);
        }

        _logger.LogInformation("Adaptör örneği güncellendi: {Id}", id);
        return patch;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        await _registry.RemoveAsync(id, ct);
        var deleted = await _repo.DeleteAsync(id, ct);
        if (deleted)
        {
            await _synchronizer.SynchronizeAsync(ct);
            _logger.LogInformation("Adaptör örneği silindi: {Id}", id);
        }
        return deleted;
    }

    /// <summary>Tek bir örneği yeniden bağlar (soket/sürücü yeniden kurulur).</summary>
    public async Task<string?> ReconnectAsync(string id, CancellationToken ct)
    {
        var entry = _registry.Get(id);
        if (entry is null) return null;
        await entry.Adapter.ReconnectAsync(ct);
        return entry.Adapter.Health.ToString();
    }

    // ─────────────────────────── yardımcılar

    private void RegisterFromRecord(AdapterInstanceRecord r)
    {
        try
        {
            var adapter = _factory.Build(r);
            _registry.Register(new RegisteredAdapter(adapter, adapter.Configuration));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Adaptör örneği '{Id}' kaydedilemedi.", r.Id);
        }
    }

    private async Task StartWithRetryAsync(string instanceName, CancellationToken ct)
    {
        const int initialDelayMs = 2000;
        const int maxDelayMs = 60000;
        var delay = initialDelayMs;
        var attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            attempt++;
            try
            {
                if (await _registry.StartAsync(instanceName, _ingestion.Writer, ct))
                {
                    _logger.LogInformation("Adaptör '{Name}' başlatıldı (deneme {Attempt}).", instanceName, attempt);
                }
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Adaptör '{Name}' başlatılamadı (deneme {Attempt}). {Delay}ms sonra yeniden denenecek.",
                    instanceName, attempt, delay);
                try { await Task.Delay(delay, ct); }
                catch (OperationCanceledException) { return; }
                delay = (int)Math.Min(delay * 2.0, maxDelayMs);
            }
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

/// <summary>Bir adaptör örneği + canlı sağlık (GET /api/adapters yanıtı).</summary>
public sealed class AdapterInstanceStatus
{
    public AdapterInstanceRecord Instance { get; set; } = new();
    public string Health { get; set; } = "Stopped";
    public int SubscribedTags { get; set; }
    public long SuccessfulReadCount { get; set; }
    public long FailedReadCount { get; set; }
    public DateTime? LastSuccessfulRead { get; set; }
}
