namespace EdgeGateway.Core.Models;

public enum ConnectivityHealthState { Unknown, Healthy, Degraded, Faulted, Disabled }
public enum DataRouteType { HttpStoreAndForward, MqttPublisher, SparkplugBPublisher }
public enum DeliveryErrorCategory { None, Transient, InvalidData, Configuration, Authentication, RemoteRejection }

/// <summary>The protocol-neutral sample accepted by the local data plane.</summary>
public sealed record NormalizedTelemetry(
    string TagId, double Value, Quality Quality, DateTimeOffset GatewayTimestamp,
    DateTimeOffset? SourceTimestamp, string Protocol, string ConnectionId,
    string? IndustrialDeviceId, string? SourceStatus);

public sealed class DataRoute
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public DataRouteType Type { get; set; }
    public bool Enabled { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public bool UseTls { get; set; }
    public int Qos { get; set; } = 1;
    public bool Retain { get; set; }
    public string TopicTemplate { get; set; } = "edgegateway/{tagId}";
    public string[] TagIds { get; set; } = [];
    public string[] DeviceIds { get; set; } = [];
    public string[] AssetIds { get; set; } = [];
    public string[] SemanticRoles { get; set; } = [];
    public Dictionary<string,string> Mappings { get; set; } = [];
    public int MaxBatchSize { get; set; } = 100;
    public int MaxBacklog { get; set; } = 10_000;
    public int RetrySeconds { get; set; } = 5;
    public long LastAcknowledgedId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int ConfigurationVersion { get; set; } = 1;
}

public sealed class DataRouteHealth
{
    public string RouteId { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public ConnectivityHealthState State { get; set; }
    public string Destination { get; set; } = string.Empty;
    public bool ConfigurationValid { get; set; }
    public DateTimeOffset? LastSuccess { get; set; }
    public DateTimeOffset? LastFailure { get; set; }
    public string? LastError { get; set; }
    public DeliveryErrorCategory ErrorCategory { get; set; }
    public DateTimeOffset? NextRetry { get; set; }
    public long Backlog { get; set; }
    public DateTimeOffset? OldestPending { get; set; }
    public long DeliveredCount { get; set; }
    public long FailedCount { get; set; }
    public long RejectedCount { get; set; }
    public long DeadLetterCount { get; set; }
}
