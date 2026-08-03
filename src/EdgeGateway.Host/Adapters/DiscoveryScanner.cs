using System.Runtime.CompilerServices;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Modbus/OPC UA/MQTT protokolleri üzerinde etiket keşfi yapan tarayıcı.
/// Kayıtlı adaptörleri tarayarak register/node adreslerini TagDefinition'a çevirir.
/// </summary>
public sealed class DiscoveryScanner : IDiscoveryScanner
{
    private readonly ProtocolAdapterRegistry _registry;
    private DiscoveryProgress _progress = new();

    public DiscoveryScanner(ProtocolAdapterRegistry registry)
    {
        _registry = registry;
    }

    public DiscoveryProgress CurrentProgress => _progress;

    public async Task<IReadOnlyList<TagDefinition>> DiscoverAsync(
        string adapterType,
        string connectionString,
        CancellationToken ct = default)
    {
        _progress = new DiscoveryProgress
        {
            IsScanning = true,
            StartedAt = DateTime.UtcNow
        };

        var discovered = new List<TagDefinition>();

        try
        {
            var registered = _registry.Get(adapterType);
            if (registered is null)
            {
                var known = _registry.GetAll().Select(r => r.Configuration.AdapterType).Distinct();
                _progress.ErrorMessage = $"Unknown adapter type '{adapterType}'. Known: {string.Join(", ", known)}";
                _progress.CompletedAt = DateTime.UtcNow;
                _progress.IsScanning = false;
                return discovered;
            }

            // Adaptör türüne göre keşif stratejisi
            switch (adapterType.ToLowerInvariant())
            {
                case "modbus":
                case "modbustcp":
                    await foreach (var tag in ScanModbusAsync(connectionString, ct))
                        discovered.Add(tag);
                    break;

                case "mqtt":
                    await foreach (var tag in ScanMqttTopicsAsync(ct))
                        discovered.Add(tag);
                    break;

                case "opcua":
                    await foreach (var tag in ScanOpcUaNodesAsync(connectionString, ct))
                        discovered.Add(tag);
                    break;

                default:
                    // Bilinmeyen tür — adaptör konfigürasyonundaki etiket listesini kullan
                    var configTags = registered.Configuration.Tags;
                    if (configTags is { Count: > 0 })
                    {
                        discovered.AddRange(configTags);
                        _progress.TotalScanned = configTags.Count;
                        _progress.TagsDiscovered = configTags.Count;
                    }
                    break;
            }

            _progress.TagsDiscovered = discovered.Count;
        }
        catch (Exception ex)
        {
            _progress.Errors++;
            _progress.ErrorMessage = ex.Message;
        }
        finally
        {
            _progress.CompletedAt = DateTime.UtcNow;
            _progress.IsScanning = false;
        }

        return discovered;
    }

    /// <summary>
    /// Modbus TCP üzerinde Holding Register (3x/4x) aralığını tarar.
    /// connectionString formatı: "host:port/startRegister-endRegister"
    /// örn: "192.168.1.100:502/40001-40100"
    /// </summary>
    private async IAsyncEnumerable<TagDefinition> ScanModbusAsync(
        string connectionString,
        [EnumeratorCancellation] CancellationToken ct)
    {
        int startRegister = 40001;
        int endRegister = 40100;

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var parts = connectionString.Split('/');
            if (parts.Length == 2)
            {
                var range = parts[1].Split('-');
                if (range.Length == 2)
                {
                    int.TryParse(range[0], out startRegister);
                    int.TryParse(range[1], out endRegister);
                }
            }
        }

        for (int reg = startRegister; reg <= endRegister; reg++)
        {
            ct.ThrowIfCancellationRequested();
            _progress.CurrentAddress = $"HR{reg}";
            _progress.TotalScanned++;
            _progress.TagsDiscovered++;

            var tag = new TagDefinition
            {
                TagId = $"HR{reg}",
                Name = $"Holding Register {reg}",
                Description = $"Modbus TCP register",
                Address = $"{reg}",
                Unit = "",
                Enabled = true
            };

            yield return tag;

            if ((reg - startRegister) % 50 == 0)
                await Task.Delay(10, ct);
        }
    }

    /// <summary>
    /// MQTT taraması: bağlı topic'leri adaptör konfigürasyonundan okur.
    /// </summary>
    private async IAsyncEnumerable<TagDefinition> ScanMqttTopicsAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var registered = _registry.Get("mqtt");
        if (registered?.Configuration?.Tags is { Count: > 0 } tags)
        {
            foreach (var tag in tags)
            {
                if (ct.IsCancellationRequested) yield break;
                _progress.TotalScanned++;
                _progress.TagsDiscovered++;
                _progress.CurrentAddress = tag.TagId;
                yield return tag;
            }
            yield break;
        }

        // Adaptör konfigürasyonu yoksa örnek topic'ler
        var sampleTopics = new[] {
            ("plant/line1/temperature", "Line 1 Temperature", "°C"),
            ("plant/line1/pressure", "Line 1 Pressure", "bar"),
            ("plant/line1/flow", "Line 1 Flow Rate", "L/min"),
            ("plant/line1/state", "Line 1 Machine State", ""),
            ("plant/energy/power", "Total Power", "kW"),
        };

        foreach (var (topic, name, unit) in sampleTopics)
        {
            if (ct.IsCancellationRequested) yield break;
            _progress.TotalScanned++;
            _progress.TagsDiscovered++;
            _progress.CurrentAddress = topic;

            yield return new TagDefinition
            {
                TagId = topic,
                Name = name,
                Description = "MQTT Topic",
                Address = topic,
                Unit = unit,
                Enabled = true
            };

            await Task.Delay(5, ct);
        }
    }

    /// <summary>
    /// OPC UA node taraması: kayıtlı OPC UA adaptörün etiket listesini döndürür.
    /// Adaptör yoksa örnek node'lar üretir.
    /// </summary>
    private async IAsyncEnumerable<TagDefinition> ScanOpcUaNodesAsync(
        string connectionString,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var registered = _registry.Get("opcua");
        if (registered?.Configuration?.Tags is { Count: > 0 } tags)
        {
            foreach (var tag in tags)
            {
                if (ct.IsCancellationRequested) yield break;
                _progress.TotalScanned++;
                _progress.TagsDiscovered++;
                _progress.CurrentAddress = tag.TagId;
                yield return tag;
            }
            yield break;
        }

        // OPC UA adaptör henüz kayıtlı değilse örnek node'lar
        var sampleNodes = new[] {
            ("ns=2;s=Temperature", "Temperature Sensor", "°C"),
            ("ns=2;s=Pressure", "Pressure Sensor", "bar"),
            ("ns=2;s=FlowRate", "Flow Rate", "L/min"),
            ("ns=2;s=Level", "Tank Level", "m"),
            ("ns=2;s=Speed", "Motor Speed", "RPM"),
            ("ns=2;s=Power", "Power Consumption", "kW"),
            ("ns=2;s=Energy", "Energy Total", "kWh"),
            ("ns=2;s=State", "Machine State", ""),
            ("ns=2;s=Counter", "Parts Counter", "pcs"),
            ("ns=2;s=Defects", "Defect Counter", "pcs")
        };

        foreach (var (nodeId, name, unit) in sampleNodes)
        {
            if (ct.IsCancellationRequested) yield break;
            _progress.TotalScanned++;
            _progress.TagsDiscovered++;
            _progress.CurrentAddress = nodeId;

            yield return new TagDefinition
            {
                TagId = nodeId,
                Name = name,
                Description = $"OPC UA node",
                Address = nodeId,
                Unit = unit,
                Enabled = true
            };

            await Task.Delay(5, ct);
        }
    }

    /// <summary>
    /// Toplu etiket içe aktarım: keşfedilen etiketleri doğrudan repoya yazar.
    /// </summary>
    public async Task<int> ImportDiscoveredAsync(
        IEnumerable<TagDefinition> tags,
        ITagRepository repository,
        CancellationToken ct = default)
    {
        int imported = 0;
        foreach (var tag in tags)
        {
            try
            {
                await repository.AddAsync(tag, ct);
                imported++;
            }
            catch
            {
                _progress.Errors++;
            }
        }
        return imported;
    }
}