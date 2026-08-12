namespace EdgeGateway.Host.Alarm;

public enum AlarmConditionState { Normal = 0, Active = 1 }
public enum AlarmAcknowledgementState { Unacknowledged = 0, Acknowledged = 1 }

public sealed record AlarmLifecycleState(
    AlarmConditionState Condition,
    AlarmAcknowledgementState Acknowledgement,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? AcknowledgedAt = null,
    string? AcknowledgedBy = null)
{
    public bool RequiresOperatorAttention => Acknowledgement == AlarmAcknowledgementState.Unacknowledged;
    public bool IsActive => Condition == AlarmConditionState.Active;
    public bool CanArchive => Condition == AlarmConditionState.Normal && Acknowledgement == AlarmAcknowledgementState.Acknowledged;
}

/// <summary>
/// Deterministic alarm lifecycle. Process condition and operator acknowledgement are
/// independent axes so a cleared-but-unacknowledged alarm cannot disappear silently.
/// </summary>
public static class AlarmLifecyclePolicy
{
    public static AlarmLifecycleState Raised(DateTimeOffset at) =>
        new(AlarmConditionState.Active, AlarmAcknowledgementState.Unacknowledged, at);

    public static AlarmLifecycleState Acknowledge(AlarmLifecycleState state, string actor, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Alarm acknowledgement requires an actor.", nameof(actor));
        if (state.Acknowledgement == AlarmAcknowledgementState.Acknowledged)
            return state;
        if (at < state.LastTransitionAt) throw new InvalidOperationException("Alarm transitions must be monotonic.");
        return state with
        {
            Acknowledgement = AlarmAcknowledgementState.Acknowledged,
            AcknowledgedAt = at,
            AcknowledgedBy = actor.Trim(),
            LastTransitionAt = at
        };
    }

    public static AlarmLifecycleState ConditionCleared(AlarmLifecycleState state, DateTimeOffset at)
    {
        if (at < state.LastTransitionAt) throw new InvalidOperationException("Alarm transitions must be monotonic.");
        if (state.Condition == AlarmConditionState.Normal) return state;
        return state with { Condition = AlarmConditionState.Normal, LastTransitionAt = at };
    }

    public static AlarmLifecycleState ConditionReturned(AlarmLifecycleState state, DateTimeOffset at)
    {
        if (at < state.LastTransitionAt) throw new InvalidOperationException("Alarm transitions must be monotonic.");
        if (state.Condition == AlarmConditionState.Active) return state;
        // A new process excursion is a new attention event even if the prior occurrence was acked.
        return state with
        {
            Condition = AlarmConditionState.Active,
            Acknowledgement = AlarmAcknowledgementState.Unacknowledged,
            AcknowledgedAt = null,
            AcknowledgedBy = null,
            LastTransitionAt = at
        };
    }
}
