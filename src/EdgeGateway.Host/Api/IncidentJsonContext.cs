using System.Text.Json.Serialization;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Maintenance;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Isolated source-generated JSON metadata for the P16 incident API. Keeping this
/// separate from EdgeJsonContext avoids duplicate source-generator hint names while
/// still preserving Native AOT-safe serialization through the resolver chain.
/// </summary>
[JsonSerializable(typeof(Incident))]
[JsonSerializable(typeof(List<Incident>))]
[JsonSerializable(typeof(IncidentAuditEntry))]
[JsonSerializable(typeof(List<IncidentAuditEntry>))]
[JsonSerializable(typeof(CreateIncidentRequest))]
[JsonSerializable(typeof(UpdateIncidentDiagnosisRequest))]
[JsonSerializable(typeof(IncidentTransitionRequest))]
[JsonSerializable(typeof(IncidentMaintenanceResult))]
[JsonSerializable(typeof(WorkOrder))]
public sealed partial class IncidentJsonContext : JsonSerializerContext;
