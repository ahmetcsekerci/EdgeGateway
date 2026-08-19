using System.Text.Json.Serialization;
using EdgeGateway.Core.Deployment;

namespace EdgeGateway.Host.Deployment;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConfigurationPackageExportRequest))]
[JsonSerializable(typeof(ConfigurationPackage))]
[JsonSerializable(typeof(ConfigurationPackagePreflightReport))]
[JsonSerializable(typeof(ConfigurationPackageStageResult))]
[JsonSerializable(typeof(ConfigurationPackageTrustInfo))]
[JsonSerializable(typeof(StagedConfigurationPackageInfo))]
[JsonSerializable(typeof(List<StagedConfigurationPackageInfo>))]
[JsonSerializable(typeof(ConfigurationRetirementRecord))]
[JsonSerializable(typeof(List<ConfigurationRetirementRecord>))]
internal sealed partial class ConfigurationPackageApiJsonContext : JsonSerializerContext;
