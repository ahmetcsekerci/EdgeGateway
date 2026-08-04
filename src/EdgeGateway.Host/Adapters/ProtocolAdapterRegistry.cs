using System.Collections.Concurrent;
using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Tüm aktif protokol adaptörlerini takip eden, iş parçacığı güvenli bellek içi kayıt.
/// Adaptör ekleme, çıkarma, başlatma, durdurma ve sorgulama işlemlerini yönetir.
/// DI konteynerinde singleton olarak kaydedilir.
/// </summary>
public sealed class ProtocolAdapterRegistry
{
    private readonly ConcurrentDictionary<string, RegisteredAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<ProtocolAdapterRegistry> _logger;

    public ProtocolAdapterRegistry(ILogger<ProtocolAdapterRegistry> logger)
    {
        _logger = logger;
    }

    /// <summary>Kayıtlı tüm adaptörleri (aktif ve durdurulmuş) döndürür.</summary>
    public IReadOnlyList<RegisteredAdapter> GetAll() => _adapters.Values.ToList().AsReadOnly();

    /// <summary>Belirtilen ada sahip adaptörü getirir, yoksa <c>null</c>.</summary>
    public RegisteredAdapter? Get(string instanceName)
    {
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            return null;
        }

        _adapters.TryGetValue(instanceName, out var entry);
        return entry;
    }

    /// <summary>
    /// Protokol tipine göre ilk kayıtlı adaptörü getirir (örn. "OPC-UA", "opcua",
    /// "OpcUa" hepsi aynı adaptörü bulur). Örnek adı eşleşmesi de kabul edilir.
    /// </summary>
    public RegisteredAdapter? GetByType(string adapterType)
    {
        var key = AdapterTypeKey.Normalize(adapterType);
        if (key.Length == 0)
        {
            return null;
        }

        // Önce örnek adı ile birebir eşleşme (geriye dönük uyumluluk).
        if (_adapters.TryGetValue(adapterType, out var byName))
        {
            return byName;
        }

        return _adapters.Values.FirstOrDefault(entry =>
            AdapterTypeKey.Normalize(entry.Adapter.AdapterType) == key
            || AdapterTypeKey.Normalize(entry.Configuration.AdapterType) == key
            || AdapterTypeKey.Normalize(entry.Configuration.InstanceName) == key);
    }

    /// <summary>Yeni bir adaptör kaydeder. Aynı isimde adaptör varsa hata fırlatır.</summary>
    public void Register(RegisteredAdapter entry)
    {
        if (!_adapters.TryAdd(entry.Configuration.InstanceName, entry))
        {
            throw new InvalidOperationException(
                $"'{entry.Configuration.InstanceName}' adında bir adaptör zaten kayıtlı.");
        }

        _logger.LogInformation(
            "Adaptör kaydedildi: {InstanceName} ({AdapterType})",
            entry.Configuration.InstanceName,
            entry.Configuration.AdapterType);
    }

    /// <summary>Kayıtlı bir adaptörü kaldırır. Adaptör çalışıyorsa önce durdurulur.</summary>
    public async Task<bool> RemoveAsync(string instanceName, CancellationToken ct = default)
    {
        if (!_adapters.TryRemove(instanceName, out var entry))
        {
            return false;
        }

        try
        {
            await entry.Adapter.StopAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Adaptör '{InstanceName}' kaldırılırken durdurma hatası.", instanceName);
        }

        try
        {
            await entry.Adapter.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Adaptör '{InstanceName}' kaldırılırken dispose hatası.", instanceName);
        }

        _logger.LogInformation("Adaptör kaldırıldı: {InstanceName}", instanceName);
        return true;
    }

    /// <summary>Belirtilen adaptörü başlatır. Zaten çalışıyorsa hata vermez.</summary>
    public async Task<bool> StartAsync(string instanceName, ChannelWriter<TagValue> output, CancellationToken ct = default)
    {
        var entry = Get(instanceName);
        if (entry is null)
        {
            _logger.LogWarning("Başlatılamadı — adaptör bulunamadı: {InstanceName}", instanceName);
            return false;
        }

        await entry.Adapter.StartAsync(output, ct);
        _logger.LogInformation("Adaptör başlatıldı: {InstanceName}", instanceName);
        return true;
    }

    /// <summary>Belirtilen adaptörü durdurur.</summary>
    public async Task<bool> StopAsync(string instanceName, CancellationToken ct = default)
    {
        var entry = Get(instanceName);
        if (entry is null)
        {
            _logger.LogWarning("Durdurulamadı — adaptör bulunamadı: {InstanceName}", instanceName);
            return false;
        }

        await entry.Adapter.StopAsync();
        _logger.LogInformation("Adaptör durduruldu: {InstanceName}", instanceName);
        return true;
    }

    /// <summary>Bir grup isme ait adaptörleri topluca başlatır.</summary>
    public async Task<int> StartManyAsync(IEnumerable<string> instanceNames, ChannelWriter<TagValue> output, CancellationToken ct = default)
    {
        var started = 0;
        foreach (var name in instanceNames)
        {
            if (await StartAsync(name, output, ct))
                started++;
        }
        return started;
    }
}

/// <summary>
/// Kayıt defterinde tutulan bir adaptör girişi. Adaptör örneğini, yapılandırmasını
/// ve çalışma zamanı meta verisini bir arada taşır.
/// </summary>
public sealed class RegisteredAdapter
{
    public RegisteredAdapter(IProtocolAdapter adapter, AdapterConfiguration configuration)
    {
        Adapter = adapter;
        Configuration = configuration;
    }

    /// <summary>Aktif adaptör örneği.</summary>
    public IProtocolAdapter Adapter { get; }

    /// <summary>Bu adaptör için yapılandırma.</summary>
    public AdapterConfiguration Configuration { get; }

    /// <summary>Adaptörün ne zaman kaydedildiği (UTC).</summary>
    public DateTime RegisteredAt { get; } = DateTime.UtcNow;
}