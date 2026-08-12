using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

public interface IIndustrialAssetRepository
{
    Task<List<Site>> ListSitesAsync(CancellationToken ct = default);
    Task<Site?> GetSiteAsync(string id, CancellationToken ct = default);
    Task SaveSiteAsync(Site site, CancellationToken ct = default);
    Task<string?> DeleteSiteAsync(string id, CancellationToken ct = default);
    Task<List<IndustrialAsset>> ListAssetsAsync(string? siteId = null, CancellationToken ct = default);
    Task<IndustrialAsset?> GetAssetAsync(string id, CancellationToken ct = default);
    Task<string?> SaveAssetAsync(IndustrialAsset asset, CancellationToken ct = default);
    Task<string?> DeleteAssetAsync(string id, CancellationToken ct = default);
    Task<List<IndustrialDevice>> ListDevicesAsync(string? assetId = null, CancellationToken ct = default);
    Task<IndustrialDevice?> GetDeviceAsync(string id, CancellationToken ct = default);
    Task<string?> SaveDeviceAsync(IndustrialDevice device, CancellationToken ct = default);
    Task<string?> DeleteDeviceAsync(string id, CancellationToken ct = default);
    Task<List<AssetTemplate>> ListTemplatesAsync(CancellationToken ct = default);
    Task<AssetTemplate?> GetTemplateAsync(string id, CancellationToken ct = default);
    Task<string?> SaveTemplateAsync(AssetTemplate template, CancellationToken ct = default);
    Task<string?> DeleteTemplateAsync(string id, CancellationToken ct = default);
    Task<AssetOperationalDetail?> GetOperationalDetailAsync(string assetId, CancellationToken ct = default);
}
