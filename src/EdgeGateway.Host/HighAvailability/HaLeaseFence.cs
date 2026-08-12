using System.Globalization;
using EdgeGateway.Core.Abstractions;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Host.HighAvailability;

/// <summary>
/// Point-in-time distributed fencing check for state-changing operations.
/// A cached local leader flag is not sufficient for control writes: the shared
/// coordinator must still name this instance and epoch as the unexpired leader.
/// Any coordinator/read/parsing failure is fail-closed.
/// </summary>
public static class HaLeaseFence
{
    private const string LeaseName = "gateway-active";

    public static async Task<HaLeaseFenceDecision> ValidateAsync(
        IGatewayLeadership leadership,
        HaOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(leadership);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled || !leadership.IsEnabled)
        {
            return HaLeaseFenceDecision.Valid(leadership.Epoch, leadership.InstanceId);
        }

        if (!leadership.IsReady)
        {
            return HaLeaseFenceDecision.Invalid("leadership-not-ready", leadership.Epoch, leadership.LeaderInstanceId);
        }

        if (!leadership.IsLeader)
        {
            return HaLeaseFenceDecision.Invalid("local-instance-is-not-leader", leadership.Epoch, leadership.LeaderInstanceId);
        }

        try
        {
            await using var connection = new SqliteConnection(
                $"Data Source={options.CoordinationPath};Mode=ReadOnly;Pooling=False");
            await connection.OpenAsync(ct);

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT leader_instance_id, lease_expires_at_utc, epoch
                FROM ha_leases
                WHERE lease_name = @Name;
                """;
            command.Parameters.AddWithValue("@Name", LeaseName);

            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return HaLeaseFenceDecision.Invalid("distributed-lease-missing", leadership.Epoch, null);
            }

            var distributedLeader = reader.GetString(0);
            var distributedEpoch = reader.GetInt64(2);
            if (!DateTimeOffset.TryParse(
                    reader.GetString(1),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var expiresAtUtc))
            {
                return HaLeaseFenceDecision.Invalid("distributed-lease-invalid", distributedEpoch, distributedLeader);
            }

            if (!string.Equals(distributedLeader, leadership.InstanceId, StringComparison.Ordinal))
            {
                return HaLeaseFenceDecision.Invalid("distributed-leader-changed", distributedEpoch, distributedLeader);
            }

            if (distributedEpoch != leadership.Epoch)
            {
                return HaLeaseFenceDecision.Invalid("distributed-epoch-changed", distributedEpoch, distributedLeader);
            }

            if (expiresAtUtc <= DateTimeOffset.UtcNow)
            {
                return HaLeaseFenceDecision.Invalid("distributed-lease-expired", distributedEpoch, distributedLeader);
            }

            return HaLeaseFenceDecision.Valid(distributedEpoch, distributedLeader);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A control/write path must not assume leadership when the coordinator
            // cannot be checked. Availability is sacrificed here to prevent split brain.
            return HaLeaseFenceDecision.Invalid(
                "distributed-fence-unavailable",
                leadership.Epoch,
                leadership.LeaderInstanceId);
        }
    }
}

public readonly record struct HaLeaseFenceDecision(
    bool IsValid,
    string Reason,
    long Epoch,
    string? LeaderInstanceId)
{
    public static HaLeaseFenceDecision Valid(long epoch, string? leaderInstanceId) =>
        new(true, "valid", epoch, leaderInstanceId);

    public static HaLeaseFenceDecision Invalid(string reason, long epoch, string? leaderInstanceId) =>
        new(false, reason, epoch, leaderInstanceId);
}
