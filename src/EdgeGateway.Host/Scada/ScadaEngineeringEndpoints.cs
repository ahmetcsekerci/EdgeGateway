using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Scada;

public static class ScadaEngineeringEndpoints
{
    public static void MapScadaEngineeringApi(this WebApplication app)
    {
        var runtime=app.MapGroup("/api/scada/runtime").RequireAuthorization(RbacPolicies.RequireViewer);
        runtime.MapGet("/screens",async(IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok((await r.GetScreensAsync(ct)).Where(x=>x.PublishedRevision is not null)));
        runtime.MapGet("/screens/{id}",async(string id,ScadaRuntimeService r,CancellationToken ct)=>(await r.GetScreenAsync(id,ct)) is { } x?Results.Ok(x):Results.NotFound());
        runtime.MapGet("/screens/{id}/snapshot",async(string id,ScadaRuntimeService r,CancellationToken ct)=>(await r.SnapshotAsync(id,ct)) is { } x?Results.Ok(x):Results.NotFound());
        var e=app.MapGroup("/api/scada").RequireAuthorization(RbacPolicies.RequireSupervisor);
        e.MapGet("/screens",async(IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.GetScreensAsync(ct)));
        e.MapGet("/screens/{id}",async(string id,IScadaEngineeringRepository r,CancellationToken ct)=>(await r.GetScreenAsync(id,ct)) is { } x?Results.Ok(x):Results.NotFound());
        e.MapGet("/screens/{id}/draft",async(string id,IScadaEngineeringRepository r,CancellationToken ct)=>(await r.GetDraftAsync(id,ct)) is { } x?Results.Ok(x):Results.NotFound());
        e.MapPut("/screens/{id}/draft",async(string id,ScadaDraftRequest b,HttpContext h,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.SaveDraftAsync(new(){Id=id,Name=b.Name,Description=b.Description,Type=b.Type,CanvasWidth=b.CanvasWidth,CanvasHeight=b.CanvasHeight,MetadataJson=b.MetadataJson},b.DocumentJson,JwtIdentity.ResolveUser(h.User),b.Summary,ct)));
        e.MapPost("/screens/{id}/validate",async(string id,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.ValidateAsync(id,ct)));
        e.MapGet("/screens/{id}/revisions",async(string id,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.GetRevisionsAsync(id,ct)));
        e.MapPost("/screens/{id}/publish",async(string id,ScadaPublishRequest b,HttpContext h,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.PublishAsync(id,JwtIdentity.ResolveUser(h.User),b.Summary,ct))).RequireAuthorization(RbacPolicies.RequireAdmin);
        e.MapPost("/screens/{id}/rollback/{revision:int}",async(string id,int revision,HttpContext h,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.RollbackAsync(id,revision,JwtIdentity.ResolveUser(h.User),ct))).RequireAuthorization(RbacPolicies.RequireAdmin);
        e.MapGet("/symbol-templates",async(IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.GetTemplatesAsync(ScadaTemplateKinds.Symbol,ct)));
        e.MapGet("/faceplate-templates",async(IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.GetTemplatesAsync(ScadaTemplateKinds.Faceplate,ct)));
        e.MapPost("/templates",async(ScadaTemplate t,HttpContext h,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.SaveTemplateAsync(t,JwtIdentity.ResolveUser(h.User),ct)));
        e.MapPost("/templates/{id}/publish",async(string id,HttpContext h,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.PublishTemplateAsync(id,JwtIdentity.ResolveUser(h.User),ct))).RequireAuthorization(RbacPolicies.RequireAdmin);
        e.MapGet("/export",async(IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.ExportAsync(ct)));
        e.MapPost("/import",async(ScadaImportRequest b,IScadaEngineeringRepository r,CancellationToken ct)=>Results.Ok(await r.ImportAsync(b.Package,b.DryRun,ct))).RequireAuthorization(RbacPolicies.RequireAdmin);
    }
}
public sealed class ScadaDraftRequest { public string Name{get;set;}=string.Empty;public string Description{get;set;}=string.Empty;public string Type{get;set;}=LayoutTypes.ScadaProcess;public int CanvasWidth{get;set;}=1920;public int CanvasHeight{get;set;}=1080;public string MetadataJson{get;set;}="{}";public string DocumentJson{get;set;}="{}";public string Summary{get;set;}="Draft saved"; }
public sealed class ScadaPublishRequest { public string Summary{get;set;}="Published"; }
public sealed class ScadaImportRequest { public ScadaPackage Package{get;set;}=new();public bool DryRun{get;set;}=true; }
