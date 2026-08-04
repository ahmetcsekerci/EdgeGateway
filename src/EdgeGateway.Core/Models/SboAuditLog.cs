namespace EdgeGateway.Core.Models;

/// <summary>
/// Select-Before-Operate (SBO) audit trail record.
/// Every tag write through the supervisory control path is logged
/// with the full lifecycle: select → confirm → execute → complete/fail.
///
/// Stored in an append-only table (SbO_AuditLog) within SQLite.
/// Retained based on the same PurgeMaxAgeDays as sensor data.
/// </summary>
public sealed class SboAuditRecord
{
    /// <summary>Auto-increment primary key.</summary>
    public long Id { get; set; }

    /// <summary>The tag that was written to.</summary>
    public string TagId { get; set; } = string.Empty;

    /// <summary>The tag name at the time of the operation (denormalized for durability).</summary>
    public string TagName { get; set; } = string.Empty;

    /// <summary>Device-level tag path (e.g., "opc.tcp://plc:4840/ns=2;s=Temp.Setpoint").</summary>
    public string? DeviceAddress { get; set; }

    /// <summary>Value written (serialised as string for safety).</summary>
    public string WrittenValue { get; set; } = string.Empty;

    /// <summary>Previous value before the write (snapshot).</summary>
    public string? PreviousValue { get; set; }

    /// <summary>Username (JWT sub claim) or "system" for automated writes.</summary>
    public string Operator { get; set; } = "system";

    /// <summary>IP address of the originating client.</summary>
    public string? ClientIp { get; set; }

    /// <summary>SBO lifecycle state.</summary>
    public SboState State { get; set; } = SboState.Selected;

    /// <summary>UTC timestamp when the operation was first selected.</summary>
    public DateTimeOffset SelectedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>UTC timestamp when confirmed by operator.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }

    /// <summary>UTC timestamp when the write was committed to the device.</summary>
    public DateTimeOffset? ExecutedAt { get; set; }

    /// <summary>UTC timestamp when the operation completed (success or fail).</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Whether the write was successful.</summary>
    public bool Success { get; set; }

    /// <summary>Error message if the write failed.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Optional free-text reason entered by the operator.</summary>
    public string? Reason { get; set; }

    /// <summary>Compose adapter instance name that executed the write.</summary>
    public string? AdapterInstance { get; set; }
}

/// <summary>
/// Select-Before-Operate (SBO) lifecycle states.
/// </summary>
public enum SboState
{
    /// <summary>Operator selected the tag for write (SBO guard started).</summary>
    Selected = 1,

    /// <summary>Operator confirmed the write after reviewing the selection.</summary>
    Confirmed = 2,

    /// <summary>Write is being transmitted to the device.</summary>
    Executing = 3,

    /// <summary>Write succeeded — value confirmed by the device.</summary>
    Completed = 4,

    /// <summary>Write failed — device rejected the value or communication error.</summary>
    Failed = 5,

    /// <summary>SBO selection timed out (no confirmation within the SBO window).</summary>
    TimedOut = 6,

    /// <summary>SBO cancelled by operator before confirmation.</summary>
    Cancelled = 7
}