using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Connectivity;
public static class ConnectivityEndpoints
{
 public static void MapConnectivityApi(this WebApplication app)
 {
  var c=app.MapGroup("/api/connectivity/connections");c.MapGet("/",(AdapterManager m,CancellationToken ct)=>m.ListWithHealthAsync(ct));c.MapGet("/{id}/health",async(string id,AdapterManager m,CancellationToken ct)=>(await m.ListWithHealthAsync(ct)).FirstOrDefault(x=>x.Instance.Id==id) is{} x?Results.Ok(x):Results.NotFound());
  var r=app.MapGroup("/api/data-routes");r.MapGet("/",(DataRouteService s,CancellationToken ct)=>s.ListAsync(ct));r.MapPost("/",async([FromBody]DataRoute x,DataRouteService s,IDataRouteRepository repo,CancellationToken ct)=>await repo.GetAsync(x.Id,ct)is not null?Results.Conflict():await SaveRoute(x,s,created:true,ct)).RequireAuthorization(RbacPolicies.RequireSupervisor);r.MapPut("/{id}",async(string id,[FromBody]DataRoute x,DataRouteService s,IDataRouteRepository repo,CancellationToken ct)=>await repo.GetAsync(id,ct)is null?Results.NotFound():await SaveRoute(SetId(x,id),s,created:false,ct)).RequireAuthorization(RbacPolicies.RequireSupervisor);r.MapDelete("/{id}",async(string id,DataRouteService s,CancellationToken ct)=>await s.DeleteAsync(id,ct)?Results.NoContent():Results.NotFound()).RequireAuthorization(RbacPolicies.RequireAdmin);r.MapGet("/{id}/health",async(string id,DataRouteService s,CancellationToken ct)=>{try{return Results.Ok(await s.HealthAsync(id,ct));}catch(KeyNotFoundException){return Results.NotFound();}});r.MapPost("/{id}/test",async(string id,DataRouteService s,CancellationToken ct)=>{try{return Results.Ok(await s.TestAsync(id,ct));}catch(KeyNotFoundException){return Results.NotFound();}}).RequireAuthorization(RbacPolicies.RequireSupervisor);
 }
 private static async Task<IResult> SaveRoute(DataRoute route,DataRouteService service,bool created,CancellationToken ct){var error=DataRouteService.Validate(route);if(error is not null)return Results.BadRequest(new ErrorResponse{Error=error});var saved=await service.SaveAsync(route,ct);return created?Results.Created($"/api/data-routes/{route.Id}",saved):Results.Ok(saved);}
 private static DataRoute SetId(DataRoute x,string id){x.Id=id;return x;}
}
