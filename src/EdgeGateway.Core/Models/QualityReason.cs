namespace EdgeGateway.Core.Models;

/// <summary>
/// Explains why a telemetry sample is not fully trustworthy. The coarse
/// <see cref="Quality"/> value remains stable for storage/query compatibility while
/// this reason gives operators and diagnostics a concrete failure cause.
/// </summary>
public enum QualityReason
{
    None = 0,
    Stale = 1,
    CommunicationFailure = 2,
    ConfigurationError = 3,
    OutOfRange = 4,
    DeviceFault = 5,
    Substituted = 6,
    Unknown = 255,
}
