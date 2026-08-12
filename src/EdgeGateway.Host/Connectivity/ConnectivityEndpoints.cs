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
  var r=app.MapGroup("/api/data-routes");r.MapGet("/",(DataRouteService s,CancellationToken ct)=>s.ListAsync(ct));r.MapPost("/",async([FromBody]DataRoute x,DataRouteService s,IDataRouteRepository repo,CancellationToken ct)=>await repo.GetAsync(x.Id,ct)is not null?Results.Conflict():Results.Created($"/api/data-routes/{x.Id}",await s.SaveAsync(x,ct))).RequireAuthorization(RbacPolicies.RequireSupervisor);r.MapPut("/{id}",async(string id,[FromBody]DataRoute x,DataRouteService s,IDataRouteRepository repo,CancellationToken ct)=>await repo.GetAsync(id,ct)is null?Results.NotFound():Results.Ok(await s.SaveAsync(SetId(x,id),ct))).RequireAuthorization(RbacPolicies.RequireSupervisor);r.MapDelete("/{id}",async(string id,DataRouteService s,CancellationToken ct)=>await s.DeleteAsync(id,ct)?Results.NoContent():Results.NotFound()).RequireAuthorization(RbacPolicies.RequireAdmin);r.MapGet("/{id}/health",async(string id,DataRouteService s,CancellationToken ct)=>{try{return Results.Ok(await s.HealthAsync(id,ct));}catch(KeyNotFoundException){return Results.NotFound();}});r.MapPost("/{id}/test",async(string id,DataRouteService s,CancellationToken ct)=>{try{return Results.Ok(await s.TestAsync(id,ct));}catch(KeyNotFoundException){return Results.NotFound();}}).RequireAuthorization(RbacPolicies.RequireSupervisor);
 }
 private static DataRoute SetId(DataRoute x,string id){x.Id=id;return x;}
}
