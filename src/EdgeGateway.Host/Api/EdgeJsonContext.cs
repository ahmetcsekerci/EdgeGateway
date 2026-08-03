using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Native AOT uyumlu JSON serileştirme için source-generated bağlam.
/// Minimal API gövde/yanıt serileştirmesinde reflection yerine bu bağlam kullanılır.
/// </summary>
[JsonSerializable(typeof(TagDefinition))]
[JsonSerializable(typeof(List<TagDefinition>))]
[JsonSerializable(typeof(ImportTagsRequest))]
[JsonSerializable(typeof(DiscoveryRequest))]
[JsonSerializable(typeof(DiscoveryResponse))]
[JsonSerializable(typeof(DiscoveryProgress))]
[JsonSerializable(typeof(RuntimeConfig))]
[JsonSerializable(typeof(TagSnapshot))]
[JsonSerializable(typeof(List<TagSnapshot>))]
[JsonSerializable(typeof(DataPoint))]
[JsonSerializable(typeof(List<DataPoint>))]
[JsonSerializable(typeof(GatewayStatus))]
[JsonSerializable(typeof(SyncStatusRecord))]
[JsonSerializable(typeof(SensorRecord))]
[JsonSerializable(typeof(AlarmRule))]
[JsonSerializable(typeof(List<AlarmRule>))]
[JsonSerializable(typeof(AlarmInstance))]
[JsonSerializable(typeof(List<AlarmInstance>))]
[JsonSerializable(typeof(AcknowledgeRequest))]
public sealed partial class EdgeJsonContext : JsonSerializerContext;