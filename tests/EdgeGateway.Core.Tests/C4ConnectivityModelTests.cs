using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Connectivity;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Core.Tests;

public sealed class C4ConnectivityModelTests:IDisposable
{
 private readonly string dir=Path.Combine(Path.GetTempPath(),"edge-c4-"+Guid.NewGuid().ToString("N"));private readonly SqliteConnectionFactory db;private readonly SqliteDataRouteRepository repo;
 public C4ConnectivityModelTests(){Directory.CreateDirectory(dir);db=new(Options.Create(new SqliteOptions{ConnectionString=$"Data Source={Path.Combine(dir,"c4.db")}"}),NullLogger<SqliteConnectionFactory>.Instance);new SqliteMigrator(db).MigrateAsync().GetAwaiter().GetResult();repo=new(db);}
 [Fact]public void Route_requires_explicit_selection_and_bounded_delivery(){var r=Route();r.TagIds=[];Assert.Contains("explicit",DataRouteService.Validate(r),StringComparison.OrdinalIgnoreCase);r.TagIds=["temperature"];r.MaxBacklog=0;Assert.Contains("bounds",DataRouteService.Validate(r),StringComparison.OrdinalIgnoreCase);r.MaxBacklog=100;Assert.Null(DataRouteService.Validate(r));}
 [Fact]public async Task Credentials_round_trip_but_never_leave_repository_or_health(){var r=Route();r.Destination="mqtt://user:secret@broker:1883/path?token=abc";r.Username="edge";r.Password="private";await repo.UpsertAsync(r);var read=await repo.GetAsync(r.Id);Assert.NotNull(read);Assert.Equal("private",read!.Password);Assert.All(await repo.ListAsync(),x=>Assert.Null(x.Password));var h=await repo.GetHealthAsync(r.Id);Assert.DoesNotContain("secret",h.Destination);Assert.DoesNotContain("token",h.Destination);}
 [Fact]public async Task C3_rows_and_sync_cursor_survive_additive_C4_migration(){using(var c=db.CreateConnection()){using var q=c.CreateCommand();q.CommandText="INSERT INTO adapter_instances(id,name,protocol,created_at) VALUES('plc','PLC','ModbusTcp',@n);INSERT INTO Tags(TagId,Name,CreatedAt,UpdatedAt) VALUES('temperature','Temperature',@n,@n);INSERT INTO SensorData(TagId,Timestamp,Value,Quality,CreatedAt) VALUES('temperature',@n,42,192,@n);INSERT OR REPLACE INTO SyncStatus(TableName,LastAcknowledgedId,LastSyncSuccess) VALUES('SensorData',17,1)";q.Parameters.AddWithValue("@n",DateTimeOffset.UtcNow.ToString("O"));await q.ExecuteNonQueryAsync();}await new SqliteMigrator(db).MigrateAsync();using var v=db.CreateConnection();foreach(var t in new[]{"adapter_instances","Tags","SensorData","data_routes"}){using var q=v.CreateCommand();q.CommandText=$"SELECT count(*) FROM {t}";var n=(long)(await q.ExecuteScalarAsync())!;if(t!="data_routes")Assert.Equal(1,n);}using(var q=v.CreateCommand()){q.CommandText="SELECT LastAcknowledgedId FROM SyncStatus WHERE TableName='SensorData'";Assert.Equal(17L,(long)(await q.ExecuteScalarAsync())!);}}
 [Fact]public void Sparkplug_route_uses_real_protobuf_and_normalized_provenance_is_explicit(){var payload=SparkplugBEncoder.EncodeDataPayload("node",null,1,[new MetricValue{MetricName="temperature",Value=21.5,Timestamp=DateTimeOffset.UtcNow,DataType="Double"}]);Assert.Equal(21.5,Assert.Single(SparkplugBEncoder.DecodePayload(payload)).Value);var n=new NormalizedTelemetry("temperature",21.5,Quality.Good,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,"OpcUa","plc","device",null);Assert.Equal("plc",n.ConnectionId);Assert.Equal("device",n.IndustrialDeviceId);}
 [Fact]public async Task Health_is_runtime_state_and_counts_failures_dead_letters_and_success(){var r=Route();await repo.UpsertAsync(r);await repo.RecordFailureAsync(r.Id,DeliveryErrorCategory.InvalidData,"mapping invalid",1,true);var failed=await repo.GetHealthAsync(r.Id);Assert.Equal(ConnectivityHealthState.Faulted,failed.State);Assert.Equal(1,failed.DeadLetterCount);await repo.RecordSuccessAsync(r.Id,9,2);var ok=await repo.GetHealthAsync(r.Id);Assert.Equal(2,ok.DeliveredCount);Assert.Null(ok.LastError);}
 private static DataRoute Route()=>new(){Id="mqtt-route",Name="Operations MQTT",Type=DataRouteType.MqttPublisher,Enabled=true,Destination="mqtt://broker:1883",TagIds=["temperature"],MaxBacklog=100};
 public void Dispose(){SqliteConnection.ClearAllPools();Directory.Delete(dir,true);}
}
