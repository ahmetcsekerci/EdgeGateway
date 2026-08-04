namespace EdgeGateway.Core.Models;

/// <summary>
/// Role-Based Access Control (RBAC) roles for the gateway.
/// Mirrors typical SCADA operator/engineer/admin hierarchy.
/// </summary>
public enum GatewayRole
{
    /// <summary>Read-only viewer — dashboards, trends, no write access.</summary>
    Viewer = 0,

    /// <summary>Operator — may acknowledge alarms and execute SBO writes.</summary>
    Operator = 1,

    /// <summary>Engineer — may modify tag definitions, alarm rules, layouts.</summary>
    Engineer = 2,

    /// <summary>Administrator — full access including user/security management.</summary>
    Admin = 3
}

/// <summary>
/// Claims-based authorization helpers for minimal API route groups.
/// </summary>
public static class GatewayClaims
{
    public const string Role = "role";
    public const string RoleViewer = "Viewer";
    public const string RoleOperator = "Operator";
    public const string RoleEngineer = "Engineer";
    public const string RoleAdmin = "Admin";

    public static GatewayRole ParseRole(string role)
    {
        return role switch
        {
            RoleAdmin => GatewayRole.Admin,
            RoleEngineer => GatewayRole.Engineer,
            RoleOperator => GatewayRole.Operator,
            _ => GatewayRole.Viewer
        };
    }

    /// <summary>Minimum role required for a protected operation.</summary>
    public static bool HasMinimumRole(string claimRole, GatewayRole minimum)
    {
        var role = ParseRole(claimRole);
        return role >= minimum;
    }
}