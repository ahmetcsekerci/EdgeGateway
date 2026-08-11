using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>Owns persistent and live protocol-adapter lifecycle.</summary>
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

    public AdapterManager(IAdapterInstanceRepository repo, AdapterInstanceFactory factory,
        ProtocolAdapterRegistry registry, IngestionWorker ingestion, AdapterTagSynchronizer synchronizer,
        RuntimeConfig config, ILogger<AdapterManager> logger)
    {
        _repo = repo; _factory = factory; _registry = registry; _ingestion = ingestion;
        _synchronizer = synchronizer; _config = config; _logger = logger;
    }

    public async Task StartAllAsync(CancellationToken ct)
    {
        if (await _repo.CountAsync(ct) == 0) await SeedDefaultsAsync(ct);
        var records = await _repo.GetAllAsync(ct);
        foreach (var r in records) RegisterFromRecord(r);
        try { await _synchronizer.SynchronizeAsync(ct); }
        catch (Exception ex) { _logger.LogError(ex, "Açılışta etiket senkronizasyonu başarısız."); }
        await Task.WhenAll(_registry.GetAll().Where(e => e.Configuration.AutoStart)
            .Select(e => StartWithRetryAsync(e.Configuration.InstanceName, ct)));
    }

    public async Task ReloadAndStartAllAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try { await StopAllCoreAsync(ct); await StartAllCoreAsync(ct); }
        finally { _lifecycleGate.Release(); }
    }

    public async Task StopAllAsync(CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try { await StopAllCoreAsync(ct); }
        finally { _lifecycleGate.Release(); }
    }

    private async Task StartAllCoreAsync(CancellationToken ct)
    {
        if (await _repo.CountAsync(ct) == 0) await SeedDefaultsAsync(ct);
        var records = await _repo.GetAllAsync(ct);
        foreach (var r in records) RegisterFromRecord(r);
        await _synchronizer.SynchronizeAsync(ct);
        await Task.WhenAll(_registry.GetAll().Where(e => e.Configuration.AutoStart)
            .Select(e => StartWithRetryAsync(e.Configuration.InstanceName, ct)));
    }

    private async Task StopAllCoreAsync(CancellationToken ct)
    {
        foreach (var entry in _registry.GetAll()) await _registry.RemoveAsync(entry.Configuration.InstanceName, ct);
    }

    private async Task SeedDefaultsAsync(CancellationToken ct)
    {
        var (opcHost, opcPort) = ParseOpcUaEndpoint(_config.OpcUaEndpoint);
        var defaults = new[]
        {
            new AdapterInstanceRecord { Id=AdapterTypeKey.Instances.OpcUa, Name="OPC UA — Primary PLC", Protocol="OpcUa", Host=opcHost, Port=opcPort, PollingIntervalMs=500, Enabled=true, SecurityPolicy=string.IsNullOrWhiteSpace(_config.OpcUaSecurityPolicy)?"None":_config.OpcUaSecurityPolicy, AuthMode=string.IsNullOrWhiteSpace(_config.OpcUaAuthMode)?"Anonymous":_config.OpcUaAuthMode },
            new AdapterInstanceRecord { Id=AdapterTypeKey.Instances.Modbus, Name="Modbus TCP — Primary Device", Protocol="ModbusTcp", Host=_config.ModbusHost, Port=_config.ModbusPort, SlaveId=_config.ModbusUnitId, PollingIntervalMs=_config.ModbusPollIntervalMs, Enabled=_config.ModbusEnabled },
            new AdapterInstanceRecord { Id=AdapterTypeKey.Instances.Mqtt, Name="MQTT — Primary Broker", Protocol="Mqtt", Host=_config.MqttHost, Port=_config.MqttPort, TopicFilter=_config.MqttTopic, Enabled=true },
        };
        foreach (var d in defaults) await _repo.UpsertAsync(d, ct);
    }

    public async Task<List<AdapterInstanceStatus>> ListWithHealthAsync(CancellationToken ct)
    {
        var records = await _repo.GetAllAsync(ct);
        return records.Select(r => { var e=_registry.Get(r.Id); return new AdapterInstanceStatus { Instance=r, Health=e?.Adapter.Health.ToString()??"Stopped", SubscribedTags=e?.Configuration.Tags?.Count??0, SuccessfulReadCount=e?.Adapter.SuccessfulReadCount??0, FailedReadCount=e?.Adapter.FailedReadCount??0, LastSuccessfulRead=e?.Adapter.LastSuccessfulRead }; }).ToList();
    }

    public async Task<AdapterInstanceRecord> CreateAsync(AdapterInstanceRecord r, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            r.CreatedAt=DateTimeOffset.UtcNow; await _repo.UpsertAsync(r,ct); RegisterFromRecord(r); await _synchronizer.SynchronizeAsync(ct);
            if (r.Enabled) await _registry.StartAsync(r.Id, _ingestion.Writer, ct);
            return r;
        }
        catch
        {
            await _registry.RemoveAsync(r.Id, CancellationToken.None);
            throw;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task<AdapterInstanceRecord?> UpdateAsync(string id, AdapterInstanceRecord patch, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            var existing=await _repo.GetByIdAsync(id,ct); if(existing is null) return null;
            patch.Id=id; patch.CreatedAt=existing.CreatedAt;
            await _registry.RemoveAsync(id,ct); await _repo.UpsertAsync(patch,ct); RegisterFromRecord(patch); await _synchronizer.SynchronizeAsync(ct);
            if(patch.Enabled) await _registry.StartAsync(id,_ingestion.Writer,ct);
            return patch;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            await _registry.RemoveAsync(id,ct); var deleted=await _repo.DeleteAsync(id,ct);
            if(deleted) await _synchronizer.SynchronizeAsync(ct); return deleted;
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task<string?> ReconnectAsync(string id, CancellationToken ct)
    {
        await _lifecycleGate.WaitAsync(ct);
        try { var e=_registry.Get(id); if(e is null) return null; await e.Adapter.ReconnectAsync(ct); return e.Adapter.Health.ToString(); }
        finally { _lifecycleGate.Release(); }
    }

    private void RegisterFromRecord(AdapterInstanceRecord r)
    {
        var adapter=_factory.Build(r); _registry.Register(new RegisteredAdapter(adapter,adapter.Configuration));
    }

    private async Task StartWithRetryAsync(string name, CancellationToken ct)
    {
        var delay=2000; var attempt=0;
        while(!ct.IsCancellationRequested)
        {
            try { attempt++; if(await _registry.StartAsync(name,_ingestion.Writer,ct)) return; }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { return; }
            catch(Exception ex) { _logger.LogWarning(ex,"Adaptör '{Name}' başlatılamadı (deneme {Attempt}).",name,attempt); }
            try { await Task.Delay(delay,ct); } catch(OperationCanceledException){ return; }
            delay=(int)Math.Min(delay*2.0,60000);
        }
    }

    private static (string Host,int Port) ParseOpcUaEndpoint(string endpoint)
    {
        try { var uri=new Uri(endpoint); return(uri.Host,uri.Port>0?uri.Port:4840); }
        catch { return(endpoint,4840); }
    }
}

public sealed class AdapterInstanceStatus
{
    public AdapterInstanceRecord Instance { get; set; }=new();
    public string Health { get; set; }="Stopped";
    public int SubscribedTags { get; set; }
    public long SuccessfulReadCount { get; set; }
    public long FailedReadCount { get; set; }
    public DateTime? LastSuccessfulRead { get; set; }
}
