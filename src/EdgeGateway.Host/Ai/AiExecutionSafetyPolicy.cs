using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Ai;

/// <summary>
/// Hard boundary between AI analysis/recommendation surfaces and operational control.
/// AI routes are advisory-only. Physical/configuration execution must leave /api/ai and
/// pass through the normal authenticated human control flow (SBO, RBAC and HA fencing).
/// </summary>
public static class AiExecutionSafetyPolicy
{
    public const string ExecutionMode = "advisory-only";
    public const string HumanControlFlow = "authenticated-operator + select-before-operate + HA-fence";

    private static readonly string[] DirectExecutionSegments =
    [
        "execute",
        "write",
        "command",
        "control",
        "actuate",
        "setpoint",
    ];

    /// <summary>
    /// Detects an AI-namespaced endpoint that attempts to expose an operational
    /// execution verb. Exact path-segment matching avoids blocking analytical names
    /// such as "control-explanation" while making accidental /api/ai/.../execute
    /// routes fail closed at middleware level.
    /// </summary>
    public static bool IsDirectExecutionAttempt(PathString path)
    {
        if (!path.StartsWithSegments("/api/ai"))
        {
            return false;
        }

        var segments = (path.Value ?? string.Empty)
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // Skip the leading "api" and "ai" segments; only operational action names
        // below the AI namespace are relevant.
        return segments.Skip(2).Any(segment =>
            DirectExecutionSegments.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }
}
