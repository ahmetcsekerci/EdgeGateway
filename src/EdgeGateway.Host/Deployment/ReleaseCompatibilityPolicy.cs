namespace EdgeGateway.Host.Deployment;

public sealed record ReleaseIdentity(int ProductMajor, int ProductMinor, int SchemaVersion)
{
    public override string ToString() => $"{ProductMajor}.{ProductMinor}/schema-{SchemaVersion}";
}

public enum ReleaseCompatibilityDecision
{
    Compatible = 0,
    RequiresMigration = 1,
    RejectFutureSchema = 2,
    RejectMajorMismatch = 3,
    RejectUnsafeDowngrade = 4,
}

public sealed record ReleaseCompatibilityResult(
    ReleaseCompatibilityDecision Decision,
    string Reason)
{
    public bool CanStart => Decision is ReleaseCompatibilityDecision.Compatible
        or ReleaseCompatibilityDecision.RequiresMigration;
}

/// <summary>
/// Deployment compatibility gate. The host may migrate an older schema forward, but it
/// must never silently run against a schema created by a newer binary or cross product
/// major boundaries without an explicit migration/restore procedure.
/// </summary>
public static class ReleaseCompatibilityPolicy
{
    public static ReleaseCompatibilityResult Evaluate(
        ReleaseIdentity binary,
        ReleaseIdentity persisted,
        bool allowExplicitDowngrade = false)
    {
        if (binary.ProductMajor != persisted.ProductMajor)
            return Reject(ReleaseCompatibilityDecision.RejectMajorMismatch,
                $"Product major mismatch: binary {binary.ProductMajor}, persisted {persisted.ProductMajor}.");

        if (persisted.SchemaVersion > binary.SchemaVersion)
            return Reject(ReleaseCompatibilityDecision.RejectFutureSchema,
                $"Persisted schema {persisted.SchemaVersion} is newer than binary schema {binary.SchemaVersion}.");

        if (binary.ProductMinor < persisted.ProductMinor && !allowExplicitDowngrade)
            return Reject(ReleaseCompatibilityDecision.RejectUnsafeDowngrade,
                $"Binary {binary.ProductMajor}.{binary.ProductMinor} is older than persisted release {persisted.ProductMajor}.{persisted.ProductMinor}.");

        if (persisted.SchemaVersion < binary.SchemaVersion)
            return new ReleaseCompatibilityResult(
                ReleaseCompatibilityDecision.RequiresMigration,
                $"Schema migration required: {persisted.SchemaVersion} -> {binary.SchemaVersion}.");

        return new ReleaseCompatibilityResult(
            ReleaseCompatibilityDecision.Compatible,
            "Release and persisted state are compatible.");
    }

    public static void EnsureCanStart(ReleaseIdentity binary, ReleaseIdentity persisted, bool allowExplicitDowngrade = false)
    {
        var result = Evaluate(binary, persisted, allowExplicitDowngrade);
        if (!result.CanStart)
            throw new InvalidOperationException($"Deployment compatibility check failed: {result.Reason}");
    }

    private static ReleaseCompatibilityResult Reject(ReleaseCompatibilityDecision decision, string reason) =>
        new(decision, reason);
}
