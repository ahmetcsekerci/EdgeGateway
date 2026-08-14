using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Tags;

public static class TagEngineeringEndpoints
{
    public static void MapTagEngineering(this WebApplication app)
    {
        var g=app.MapGroup("/api/tag-engineering").RequireAuthorization(RbacPolicies.RequireViewer);
        g.MapGet("/tags",([AsParameters] TagQuery q,TagEngineeringService s,CancellationToken ct)=>s.SearchAsync(q.Page,q.PageSize,q.Search,q.AssetId,q.DeviceId,q.Connection,q.Protocol,q.SemanticRole,q.Enabled,q.Writable,q.ScanClass,q.HistorianPolicy,ct));
        g.MapGet("/scan-classes",(TagEngineeringService s,CancellationToken ct)=>s.ScanClassesAsync(ct));
        g.MapGet("/historian-policies",(TagEngineeringService s,CancellationToken ct)=>s.HistorianPoliciesAsync(ct));
        g.MapPost("/validate",(TagDefinition t,TagEngineeringService s,CancellationToken ct)=>s.ValidateAsync(t,ct)).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapPost("/bulk/preview",(TagBulkPatch p,TagEngineeringService s,CancellationToken ct)=>s.PlanBulkAsync(p,ct)).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapPost("/bulk/apply",Apply).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapPost("/templates/preview",(TemplateInstantiationRequest r,TagEngineeringService s,CancellationToken ct)=>s.InstantiateAsync(r,ct)).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapPost("/templates/apply",Apply).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapPost("/imports/{format}/preview",PreviewImport).RequireAuthorization(RbacPolicies.RequireSupervisor).DisableAntiforgery();
        g.MapPost("/imports/apply",Apply).RequireAuthorization(RbacPolicies.RequireSupervisor);
        g.MapGet("/export/csv",async(TagEngineeringService s,CancellationToken ct)=>Results.File(await s.ExportCsvAsync(ct),"text/csv; charset=utf-8","tags.csv"));
        g.MapGet("/export/xlsx",async(TagEngineeringService s,CancellationToken ct)=>Results.File(await s.ExportXlsxAsync(ct),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","tags.xlsx"));
        g.MapGet("/tags/{id:long}/impact",async(long id,TagEngineeringService s,CancellationToken ct)=>{try{return Results.Ok(await s.ImpactAsync(id,ct));}catch(KeyNotFoundException){return Results.NotFound();}});
        g.MapDelete("/tags/{id:long}",Delete).RequireAuthorization(RbacPolicies.RequireAdmin);
    }
    private static async Task<IResult> PreviewImport(string format,HttpRequest request,TagEngineeringService s,CancellationToken ct)
    {try{await using var upload=await BoundedUpload.ReadAsync(request.Body,request.ContentLength,TagEngineeringService.MaxFileBytes,ct);var rows=format.ToLowerInvariant() switch{"csv"=>await s.ParseCsvAsync(upload,ct),"xlsx"=>await s.ParseXlsxAsync(upload,ct),_=>throw new InvalidDataException("Format must be csv or xlsx")};return Results.Ok(await s.PlanAsync(rows,$"{format.ToUpperInvariant()} import",ct));}catch(UploadTooLargeException){return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);}catch(Exception e) when(e is not OperationCanceledException){return Results.BadRequest(new{error=e.Message});}}
    private static async Task<IResult> Apply(TagEngineeringApplyRequest r,HttpContext context,TagEngineeringService s,CancellationToken ct)
    {try{return Results.Ok(new{changed=await s.ApplyAsync(r.Plan,context.User.Identity?.Name??"unknown",r.Reason,ct),batchId=r.Plan.BatchId});}catch(InvalidOperationException e){return Results.Conflict(new{error=e.Message});}}
    private static async Task<IResult> Delete(long id,TagEngineeringService s,CancellationToken ct){try{await s.DeleteAsync(id,ct);return Results.NoContent();}catch(TagDependencyException e){return Results.Conflict(e.Impact);}catch(KeyNotFoundException){return Results.NotFound();}}
}
public sealed class TagQuery { public int Page {get;set;}=1;public int PageSize{get;set;}=50;public string? Search{get;set;}public string? AssetId{get;set;}public string? DeviceId{get;set;}public string? Connection{get;set;}public string? Protocol{get;set;}public string? SemanticRole{get;set;}public bool? Enabled{get;set;}public bool? Writable{get;set;}public string? ScanClass{get;set;}public string? HistorianPolicy{get;set;} }
