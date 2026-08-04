using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// SQLite'taki etiket tanımlarını kayıtlı protokol adaptörlerine dağıtır.
/// Keşif sonrası içe aktarımda ve ağ geçidi açılışında çağrılır; böylece
/// yeni içe aktarılan etiketler yeniden başlatma gerekmeden abone edilir.
/// </summary>
public sealed class AdapterTagSynchronizer
{
    private readonly ProtocolAdapterRegistry _registry;
    private readonly ITagRepository _repository;
    private readonly ILogger<AdapterTagSynchronizer> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public AdapterTagSynchronizer(
        ProtocolAdapterRegistry registry,
        ITagRepository repository,
        ILogger<AdapterTagSynchronizer> logger)
    {
        _registry = registry;
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Etkin etiketleri veritabanından okur, protokol/örnek eşleşmesine göre
    /// adaptörlere böler ve her adaptörün abonelik setini yeniler.
    /// </summary>
    /// <returns>Adaptörlere atanan toplam etiket sayısı.</returns>
    public async Task<int> SynchronizeAsync(CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct);
        try
        {
            var allTags = await _repository.GetAllAsync(ct);

            // Hesaplanan etiketler fiziksel bir düğüme karşılık gelmez; adaptöre
            // gönderilirse "geçersiz NodeId" uyarısı üretirler.
            var enabledTags = allTags.Where(t => t.Enabled && !t.IsCalculated).ToList();
            var adapters = _registry.GetAll();

            if (adapters.Count == 0)
            {
                _logger.LogWarning(
                    "Etiket senkronizasyonu atlandı: kayıtlı adaptör yok ({Count} etkin etiket bekliyor).",
                    enabledTags.Count);
                return 0;
            }

            var assignedTotal = 0;

            foreach (var entry in adapters)
            {
                var adapterTags = enabledTags
                    .Where(tag => Matches(tag, entry))
                    .ToList();

                entry.Configuration.Tags = adapterTags;

                try
                {
                    await entry.Adapter.UpdateTagMappingsAsync(adapterTags, ct);
                    assignedTotal += adapterTags.Count;

                    _logger.LogInformation(
                        "Adaptör '{Instance}' ({Type}) için {Count} etiket senkronize edildi.",
                        entry.Configuration.InstanceName,
                        entry.Adapter.AdapterType,
                        adapterTags.Count);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Adaptör '{Instance}' etiket senkronizasyonu başarısız.",
                        entry.Configuration.InstanceName);
                }
            }

            var unassigned = enabledTags.Count(tag => !adapters.Any(entry => Matches(tag, entry)));
            if (unassigned > 0)
            {
                _logger.LogWarning(
                    "{Count} etkin etiket hiçbir adaptöre eşleşmedi (Protocol/AdapterInstance alanlarını kontrol edin).",
                    unassigned);
            }

            return assignedTotal;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    /// <summary>
    /// Etiketin bir adaptöre ait olup olmadığını belirler. Öncelik sırası:
    /// açık örnek adı (AdapterInstance) → protokol tipi (Protocol).
    /// </summary>
    private static bool Matches(TagDefinition tag, RegisteredAdapter entry)
    {
        if (!string.IsNullOrWhiteSpace(tag.AdapterInstance))
        {
            return string.Equals(
                tag.AdapterInstance,
                entry.Configuration.InstanceName,
                StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(tag.Protocol))
        {
            var tagKey = AdapterTypeKey.Normalize(tag.Protocol);
            return tagKey == AdapterTypeKey.Normalize(entry.Adapter.AdapterType)
                || tagKey == AdapterTypeKey.Normalize(entry.Configuration.AdapterType);
        }

        return false;
    }
}
