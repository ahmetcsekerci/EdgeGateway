namespace EdgeGateway.Core.Abstractions;

/// <summary>Live, persisted preference for the 48-hour demo history window.</summary>
public interface IDemoModeSettings
{
    bool DemoMode { get; }
}
