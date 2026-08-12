using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Assets;

public static class IndustrialAssetEndpoints
{
    public static void MapIndustrialAssetApi(this WebApplication app)
    {
        var sites=app.MapGroup("/api/sites").RequireAuthorization(RbacPolicies.RequireViewer);
        sites.MapGet("/",(IIndustrialAssetRepository r,CancellationToken c)=>r.ListSitesAsync(c));
        sites.MapGet("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>(await r.GetSiteAsync(id,c)) is {} x?Results.Ok(x):Results.NotFound());
        sites.MapPost("/",SaveSite).RequireAuthorization(RbacPolicies.RequireSupervisor);
        sites.MapPut("/{id}",async(string id,Site x,IIndustrialAssetRepository r,CancellationToken c)=>{x.Id=id;await r.SaveSiteAsync(x,c);return Results.Ok(x);}).RequireAuthorization(RbacPolicies.RequireSupervisor);
        sites.MapDelete("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>Conflict(await r.DeleteSiteAsync(id,c))).RequireAuthorization(RbacPolicies.RequireAdmin);

        var assets=app.MapGroup("/api/assets").RequireAuthorization(RbacPolicies.RequireViewer);
        assets.MapGet("/",(string? siteId,IIndustrialAssetRepository r,CancellationToken c)=>r.ListAssetsAsync(siteId,c));
        assets.MapGet("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>(await r.GetAssetAsync(id,c)) is {} x?Results.Ok(x):Results.NotFound());
        assets.MapGet("/{id}/operational-detail",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>(await r.GetOperationalDetailAsync(id,c)) is {} x?Results.Ok(x):Results.NotFound());
        assets.MapPost("/",SaveAsset).RequireAuthorization(RbacPolicies.RequireSupervisor);
        assets.MapPut("/{id}",async(string id,IndustrialAsset x,IIndustrialAssetRepository r,CancellationToken c)=>{x.Id=id;var e=await r.SaveAssetAsync(x,c);return e is null?Results.Ok(x):Results.Conflict(new ErrorResponse{Error=e});}).RequireAuthorization(RbacPolicies.RequireSupervisor);
        assets.MapPost("/{id}/move",async(string id,MoveAssetRequest m,IIndustrialAssetRepository r,CancellationToken c)=>{var x=await r.GetAssetAsync(id,c);if(x is null)return Results.NotFound();x.ParentId=m.ParentId;var e=await r.SaveAssetAsync(x,c);return e is null?Results.Ok(x):Results.Conflict(new ErrorResponse{Error=e});}).RequireAuthorization(RbacPolicies.RequireSupervisor);
        assets.MapDelete("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>Conflict(await r.DeleteAssetAsync(id,c))).RequireAuthorization(RbacPolicies.RequireAdmin);

        var devices=app.MapGroup("/api/devices").RequireAuthorization(RbacPolicies.RequireViewer);
        devices.MapGet("/",(string? assetId,IIndustrialAssetRepository r,CancellationToken c)=>r.ListDevicesAsync(assetId,c));
        devices.MapGet("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>(await r.GetDeviceAsync(id,c)) is {} x?Results.Ok(x):Results.NotFound());
        devices.MapPost("/",SaveDevice).RequireAuthorization(RbacPolicies.RequireSupervisor);
        devices.MapPut("/{id}",async(string id,IndustrialDevice x,IIndustrialAssetRepository r,CancellationToken c)=>{x.Id=id;var e=await r.SaveDeviceAsync(x,c);return e is null?Results.Ok(x):Results.Conflict(new ErrorResponse{Error=e});}).RequireAuthorization(RbacPolicies.RequireSupervisor);
        devices.MapDelete("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>Conflict(await r.DeleteDeviceAsync(id,c))).RequireAuthorization(RbacPolicies.RequireAdmin);

        var templates=app.MapGroup("/api/asset-templates").RequireAuthorization(RbacPolicies.RequireViewer);
        templates.MapGet("/",(IIndustrialAssetRepository r,CancellationToken c)=>r.ListTemplatesAsync(c));
        templates.MapGet("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>(await r.GetTemplateAsync(id,c)) is {} x?Results.Ok(x):Results.NotFound());
        templates.MapPost("/",SaveTemplate).RequireAuthorization(RbacPolicies.RequireSupervisor);
        templates.MapPut("/{id}",async(string id,AssetTemplate x,IIndustrialAssetRepository r,CancellationToken c)=>{x.Id=id;var e=await r.SaveTemplateAsync(x,c);return e is null?Results.Ok(x):Results.Conflict(new ErrorResponse{Error=e});}).RequireAuthorization(RbacPolicies.RequireSupervisor);
        templates.MapDelete("/{id}",async(string id,IIndustrialAssetRepository r,CancellationToken c)=>Conflict(await r.DeleteTemplateAsync(id,c))).RequireAuthorization(RbacPolicies.RequireAdmin);
    }
    private static async Task<IResult> SaveSite(Site x,IIndustrialAssetRepository r,CancellationToken c){if(string.IsNullOrWhiteSpace(x.Name))return Results.BadRequest(new ErrorResponse{Error="Name is required"});await r.SaveSiteAsync(x,c);return Results.Created($"/api/sites/{x.Id}",x);}
    private static async Task<IResult> SaveAsset(IndustrialAsset x,IIndustrialAssetRepository r,CancellationToken c){var e=await r.SaveAssetAsync(x,c);return e is null?Results.Created($"/api/assets/{x.Id}",x):Results.Conflict(new ErrorResponse{Error=e});}
    private static async Task<IResult> SaveDevice(IndustrialDevice x,IIndustrialAssetRepository r,CancellationToken c){var e=await r.SaveDeviceAsync(x,c);return e is null?Results.Created($"/api/devices/{x.Id}",x):Results.Conflict(new ErrorResponse{Error=e});}
    private static async Task<IResult> SaveTemplate(AssetTemplate x,IIndustrialAssetRepository r,CancellationToken c){var e=await r.SaveTemplateAsync(x,c);return e is null?Results.Created($"/api/asset-templates/{x.Id}",x):Results.Conflict(new ErrorResponse{Error=e});}
    private static IResult Conflict(string? e)=>e is null?Results.NoContent():e=="Not found"?Results.NotFound():Results.Conflict(new ErrorResponse{Error=e});
}
public sealed class MoveAssetRequest { public string? ParentId { get; set; } }
