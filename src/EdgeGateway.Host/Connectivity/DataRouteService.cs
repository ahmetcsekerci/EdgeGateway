using System.Text.Json;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Sqlite;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

namespace EdgeGateway.Host.Connectivity;

public sealed class DataRouteService(IDataRouteRepository routes, ISqliteConnectionFactory db, ILogger<DataRouteService> log)
{
    public static string? Validate(DataRoute r)
    {
        if(string.IsNullOrWhiteSpace(r.Name))return "Name is required.";
        if(!Uri.TryCreate(r.Destination,UriKind.Absolute,out var u))return "Destination must be an absolute URI.";
        if(r.Type==DataRouteType.HttpStoreAndForward&&u.Scheme is not ("http" or "https"))return "HTTP route requires HTTP(S).";
        if(r.Type!=DataRouteType.HttpStoreAndForward&&u.Scheme is not ("mqtt" or "mqtts"))return "Publisher route requires mqtt:// or mqtts://.";
        if(r.Type!=DataRouteType.HttpStoreAndForward&&u.Scheme=="mqtts"&&!r.UseTls)return "mqtts:// routes require TLS to be enabled.";
        if(!r.UseTls&&(!string.IsNullOrWhiteSpace(r.CaCertificatePath)||!string.IsNullOrWhiteSpace(r.ClientCertificatePath)||!string.IsNullOrWhiteSpace(r.ClientCertificatePassword)||!string.IsNullOrWhiteSpace(r.TlsTargetHost)))return "MQTT certificate configuration requires TLS.";
        if(!string.IsNullOrWhiteSpace(r.ClientCertificatePassword)&&string.IsNullOrWhiteSpace(r.ClientCertificatePath))return "A client certificate password requires a client certificate path.";
        if(r.TagIds.Length+r.DeviceIds.Length+r.AssetIds.Length+r.SemanticRoles.Length==0)return "An explicit Tag, Device, Asset, or Semantic Role selection is required.";
        if(r.Qos is <0 or >2)return "QoS must be 0, 1, or 2.";
        if(r.MaxBatchSize is <1 or >1000||r.MaxBacklog is <1 or >1_000_000||r.RetrySeconds is <1 or >3600)return "Delivery bounds are invalid.";
        return null;
    }
    public async Task<IReadOnlyList<DataRoute>> ListAsync(CancellationToken ct)=>await routes.ListAsync(ct);
    public async Task<DataRoute> SaveAsync(DataRoute route,CancellationToken ct){var e=Validate(route);if(e is not null)throw new ArgumentException(e);await routes.UpsertAsync(route,ct);route.Password=null;route.ClientCertificatePassword=null;return route;}
    public Task<bool> DeleteAsync(string id,CancellationToken ct)=>routes.DeleteAsync(id,ct);
    public Task<DataRouteHealth> HealthAsync(string id,CancellationToken ct)=>routes.GetHealthAsync(id,ct);
    public async Task<DataRouteTestResult> TestAsync(string id,CancellationToken ct){var r=await routes.GetAsync(id,ct)??throw new KeyNotFoundException(id);var error=Validate(r);if(error is not null)return new(false,error);try{if(r.Type==DataRouteType.HttpStoreAndForward){using var c=new HttpClient{Timeout=TimeSpan.FromSeconds(5)};using var m=new HttpRequestMessage(HttpMethod.Head,r.Destination);var x=await c.SendAsync(m,ct);return new(x.IsSuccessStatusCode,$"HTTP {(int)x.StatusCode}");}await PublishAsync(r,"connectivity.test",0,DateTimeOffset.UtcNow,ct);return new(true,"Publish acknowledged by broker.");}catch(Exception ex){log.LogWarning(ex,"Data route {RouteId} destination test failed",r.Id);return new(false,ex.Message);}}
    internal async Task<int> DeliverOnceAsync(DataRoute route,CancellationToken ct)
    {
        var rows=Read(route);if(rows.Count==0)return 0;
        if(route.Type==DataRouteType.HttpStoreAndForward){using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(15)};var target=new HttpStoreAndForwardTarget(http,new Uri(route.Destination),route.Password,3);var result=await target.PushAsync(rows.Select(x=>new SensorRecord{Id=x.Id,TagId=x.Tag,Value=x.Value,Timestamp=x.Timestamp,CreatedAt=x.Timestamp,Quality=Quality.Good}).ToList(),ct);if(!result.Success)throw new InvalidOperationException(result.ErrorMessage);}else foreach(var x in rows)await PublishAsync(route,x.Tag,x.Value,x.Timestamp,ct);
        await routes.RecordSuccessAsync(route.Id,rows[^1].Id,rows.Count,ct);return rows.Count;
    }
    private List<Row> Read(DataRoute route){using var c=db.CreateConnection();using var q=c.CreateCommand();q.CommandText=$"SELECT s.Id,s.TagId,s.Value,s.Timestamp FROM SensorData s LEFT JOIN Tags t ON t.TagId=s.TagId WHERE s.Id>@id AND ({string.Join(" OR ",route.TagIds.Select((_,i)=>$"s.TagId=@t{i}").Concat(route.DeviceIds.Select((_,i)=>$"t.DeviceId=@d{i}")).Concat(route.AssetIds.Select((_,i)=>$"t.AssetId=@a{i}")).Concat(route.SemanticRoles.Select((_,i)=>$"t.SemanticRole=@s{i}")))}) ORDER BY s.Id LIMIT @take";q.Parameters.AddWithValue("@id",route.LastAcknowledgedId);q.Parameters.AddWithValue("@take",Math.Min(route.MaxBatchSize,route.MaxBacklog));for(var i=0;i<route.TagIds.Length;i++)q.Parameters.AddWithValue($"@t{i}",route.TagIds[i]);for(var i=0;i<route.DeviceIds.Length;i++)q.Parameters.AddWithValue($"@d{i}",route.DeviceIds[i]);for(var i=0;i<route.AssetIds.Length;i++)q.Parameters.AddWithValue($"@a{i}",route.AssetIds[i]);for(var i=0;i<route.SemanticRoles.Length;i++)q.Parameters.AddWithValue($"@s{i}",route.SemanticRoles[i]);using var r=q.ExecuteReader();var x=new List<Row>();while(r.Read())x.Add(new(r.GetInt64(0),r.GetString(1),r.GetDouble(2),DateTimeOffset.Parse(r.GetString(3))));return x;}
    private static async Task PublishAsync(DataRoute r,string tag,double value,DateTimeOffset timestamp,CancellationToken ct){if(r.Type==DataRouteType.HttpStoreAndForward)throw new InvalidOperationException("The canonical HTTP route is delivered by the ACK-validated store-and-forward worker.");var uri=new Uri(r.Destination);using var mqtt=new MqttFactory().CreateMqttClient();var b=new MqttClientOptionsBuilder().WithTcpServer(uri.Host,uri.Port>0?uri.Port:(r.UseTls?8883:1883)).WithClientId($"edge-route-{r.Id}");if(!string.IsNullOrEmpty(r.Username))b.WithCredentials(r.Username,r.Password);if(r.UseTls)MqttTlsSecurity.Configure(b,uri.Host,r.CaCertificatePath,r.ClientCertificatePath,r.ClientCertificatePassword,r.TlsTargetHost,r.CheckCertificateRevocation);await mqtt.ConnectAsync(b.Build(),ct);var external=r.Mappings.TryGetValue(tag,out var mapped)?mapped:tag;byte[] payload;string topic;if(r.Type==DataRouteType.SparkplugBPublisher){topic=SparkplugBEncoder.BuildTopic("EdgeGateway",SparkplugBEncoder.MessageType.NDATA,r.Id);payload=SparkplugBEncoder.EncodeDataPayload(r.Id,null,0,[new MetricValue{MetricName=external,Value=value,Timestamp=timestamp,DataType="Double"}]);}else{topic=r.TopicTemplate.Replace("{tagId}",external,StringComparison.Ordinal);payload=JsonSerializer.SerializeToUtf8Bytes(new{tagId=tag,value,quality="Good",gatewayTimestamp=timestamp,externalName=external});}var msg=new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithQualityOfServiceLevel((MqttQualityOfServiceLevel)r.Qos);if(r.Retain)msg.WithRetainFlag();await mqtt.PublishAsync(msg.Build(),ct);await mqtt.DisconnectAsync();}
    private sealed record Row(long Id,string Tag,double Value,DateTimeOffset Timestamp);
}
public sealed record DataRouteTestResult(bool Success,string Message);

public sealed class DataRouteWorker(IDataRouteRepository repo,DataRouteService service,ILogger<DataRouteWorker> log):BackgroundService
{
 internal async Task<IReadOnlyList<DataRoute>> LoadEnabledRoutesAsync(CancellationToken ct)
 {
  var result=new List<DataRoute>();
  foreach(var summary in await repo.ListAsync(ct))
  {
   if(!summary.Enabled)continue;
   var route=await repo.GetAsync(summary.Id,ct);
   if(route?.Enabled==true)result.Add(route);
  }
  return result;
 }
 protected override async Task ExecuteAsync(CancellationToken ct){await Task.Delay(1000, ct);while(!ct.IsCancellationRequested){foreach(var r in await LoadEnabledRoutesAsync(ct)){try{await service.DeliverOnceAsync(r,ct);}catch(OperationCanceledException)when(ct.IsCancellationRequested){return;}catch(Exception ex){log.LogWarning(ex,"Route delivery failed for {RouteId}; acquisition remains active",r.Id);await repo.RecordFailureAsync(r.Id,DeliveryErrorCategory.Transient,ex.Message,0,false,ct);}}await Task.Delay(1000,ct);}}
}
