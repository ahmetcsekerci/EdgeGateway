using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>Operator-facing, protocol-neutral adapter diagnostics snapshot.</summary>
public sealed class AdapterDiagnosticsSnapshot
{
    public string InstanceId { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public string Health { get; set; } = string.Empty;
    public int SubscribedTags { get; set; }
    public long SuccessfulReads { get; set; }
    public long FailedReads { get; set; }
    public long TotalReads { get; set; }
    public double SuccessRatePercent { get; set; }
    public DateTime? LastSuccessfulRead { get; set; }
    public bool IsStale { get; set; }
    public double? StaleForSeconds { get; set; }
    public string Quality { get; set; } = EdgeGateway.Core.Models.Quality.Bad.ToString();
    public string QualityReason { get; set; } = EdgeGateway.Core.Models.QualityReason.CommunicationFailure.ToString();
}

/// <summary>
/// Converts protocol-specific counters into stable industrial diagnostics semantics.
/// Staleness is derived from the configured scan interval rather than a global magic
/// value, with a floor that avoids false alarms on slow devices.
/// </summary>
public static class AdapterDiagnostics
{
    private static readonly TimeSpan MinimumStaleAfter = TimeSpan.FromSeconds(10);

    public static AdapterDiagnosticsSnapshot Create(
        AdapterInstanceRecord record,
        RegisteredAdapter? entry,
        DateTimeOffset now)
    {
        var adapter = entry?.Adapter;
        var successes = adapter?.SuccessfulReadCount ?? 0;
        var failures = adapter?.FailedReadCount ?? 0;
        var total = successes + failures;
        var last = adapter?.LastSuccessfulRead;
        var staleAfter = TimeSpan.FromMilliseconds(Math.Max(record.PollingIntervalMs * 5L, MinimumStaleAfter.TotalMilliseconds));
        var staleFor = last is null ? (double?)null : Math.Max(0, (now.UtcDateTime - last.Value.ToUniversalTime()).TotalSeconds);
        var isRunning = adapter is not null && adapter.Health != AdapterHealth.Stopped;
        var isStale = isRunning && (last is null || staleFor > staleAfter.TotalSeconds);

        var (quality, reason) = ResolveQuality(record, adapter, isStale);

        return new AdapterDiagnosticsSnapshot
        {
            InstanceId = record.Id,
            Protocol = record.Protocol,
            Health = adapter?.Health.ToString() ?? AdapterHealth.Stopped.ToString(),
            SubscribedTags = entry?.Configuration.Tags?.Count ?? 0,
            SuccessfulReads = successes,
            FailedReads = failures,
            TotalReads = total,
            SuccessRatePercent = total == 0 ? 0 : Math.Round(successes * 100d / total, 2),
            LastSuccessfulRead = last,
            IsStale = isStale,
            StaleForSeconds = staleFor is null ? null : Math.Round(staleFor.Value, 1),
            Quality = quality.ToString(),
            QualityReason = reason.ToString(),
        };
    }

    private static (Quality Quality, QualityReason Reason) ResolveQuality(
        AdapterInstanceRecord record,
        IProtocolAdapter? adapter,
        bool stale)
    {
        if (!record.Enabled || adapter is null || adapter.Health == AdapterHealth.Stopped)
            return (Quality.Bad, QualityReason.ConfigurationError);
        if (adapter.Health == AdapterHealth.Faulted)
            return (Quality.Bad, QualityReason.DeviceFault);
        if (adapter.Health == AdapterHealth.Degraded)
            return (Quality.Bad, QualityReason.CommunicationFailure);
        if (stale)
            return (Quality.Uncertain, QualityReason.Stale);
        return (Quality.Good, QualityReason.None);
    }
}
