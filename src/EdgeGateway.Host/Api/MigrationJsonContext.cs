using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Migration;

namespace EdgeGateway.Host.Api;

[JsonSerializable(typeof(MigrationProject))]
[JsonSerializable(typeof(List<MigrationProject>))]
[JsonSerializable(typeof(ShadowTagMapping))]
[JsonSerializable(typeof(List<ShadowTagMapping>))]
[JsonSerializable(typeof(ShadowReferenceSample))]
[JsonSerializable(typeof(List<ShadowReferenceSample>))]
[JsonSerializable(typeof(ShadowParityItem))]
[JsonSerializable(typeof(List<ShadowParityItem>))]
[JsonSerializable(typeof(ShadowParityReport))]
[JsonSerializable(typeof(CreateMigrationProjectRequest))]
[JsonSerializable(typeof(ReplaceMigrationMappingsRequest))]
[JsonSerializable(typeof(ShadowReferenceBatchRequest))]
[JsonSerializable(typeof(ShadowReferenceIngestResult))]
public sealed partial class MigrationJsonContext : JsonSerializerContext;
