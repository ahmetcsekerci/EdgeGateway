namespace EdgeGateway.Core.Models;

/// <summary>
/// Executive dashboard alarm summary aggregating active and historical alarm counts.
/// </summary>
public sealed class AlarmSummary
{
    public int CriticalActive { get; set; }
    public int WarningActive { get; set; }
    public int InfoActive { get; set; }
    public int TotalToday { get; set; }
    public int Unacknowledged { get; set; }
}