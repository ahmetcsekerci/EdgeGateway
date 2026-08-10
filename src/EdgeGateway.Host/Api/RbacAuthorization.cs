using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Api;

// ===================================================================
// SCADA Role-Based Access Control (RBAC)
// ===================================================================
//
// Role hierarchy (least → most privileged):
//   viewer     — Read-only access to dashboards, live telemetry, alarm console.
//                Cannot acknowledge alarms, write tags, modify config, or import tags.
//   operator   — Full process control: acknowledge alarms, write tag values (SBO),
//                import discovered tags, view all dashboards.
//   supervisor — Operator + config management: adapter config, deadband/retention
//                settings, SMTP config, alarm rule CRUD.
//   admin      — Full platform access: user management, JWT secret rotation,
//                purge overrides, AI model configuration, DB migration triggers.
//
// Each role INHERITS all permissions of lower roles. This is enforced by
// the RequireRoleAttribute which checks the numeric role level against the
// minimum required level.

/// <summary>Numeric role level. Higher = more privilege.</summary>
public enum RbacRoleLevel : int
{
    Viewer = 0,
    Operator = 100,
    Supervisor = 200,
    Admin = 300
}

/// <summary>Role name constants used in JWT claims and configuration.</summary>
public static class RbacRoles
{
    public const string Admin = "admin";
    public const string Supervisor = "supervisor";
    public const string Operator = "operator";
    public const string Viewer = "viewer";

    /// <summary>Convert a role string to its numeric level. Unknown roles map to Viewer.</summary>
    public static RbacRoleLevel ToLevel(string? role)
    {
        return role?.ToLowerInvariant() switch
        {
            Admin => RbacRoleLevel.Admin,
            Supervisor => RbacRoleLevel.Supervisor,
            Operator => RbacRoleLevel.Operator,
            Viewer => RbacRoleLevel.Viewer,
            _ => RbacRoleLevel.Viewer
        };
    }

    /// <summary>All valid role names for validation.</summary>
    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Admin, Supervisor, Operator, Viewer
    };
}

/// <summary>
/// AOT-compatible authorization policy names.
/// In production, this integrates with ASP.NET Core's built-in
/// <c>[Authorize(Policy = "...")]</c> attribute. For Native AOT the
/// policy names are compile-time constants.
/// </summary>
public static class RbacPolicies
{
    public const string RequireAdmin = "RequireAdmin";
    public const string RequireSupervisor = "RequireSupervisor";
    public const string RequireOperator = "RequireOperator";
    public const string RequireViewer = "RequireViewer";
}

/// <summary>
/// AOT-compatible authorization handler that checks the "role" claim
/// against the minimum required role level. This avoids reflection-based
/// policy evaluation which would fail under Native AOT.
/// </summary>
public sealed class RbacRequirement : IAuthorizationRequirement
{
    public RbacRoleLevel MinimumLevel { get; }

    public RbacRequirement(RbacRoleLevel minimumLevel)
    {
        MinimumLevel = minimumLevel;
    }
}

public sealed class RbacAuthorizationHandler : AuthorizationHandler<RbacRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RbacRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        var roleClaim = context.User.FindFirstValue("role")
            ?? context.User.FindFirstValue(ClaimTypes.Role);
        var userLevel = RbacRoles.ToLevel(roleClaim);

        if (userLevel >= requirement.MinimumLevel)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Extension methods to register and configure RBAC authorization
/// in the ASP.NET Core DI container.
/// </summary>
public static class RbacServiceCollectionExtensions
{
    /// <summary>
    /// Registers RBAC authorization policies and the custom handler.
    /// Call this after <c>builder.Services.AddAuthorization()</c>.
    /// </summary>
    public static IServiceCollection AddRbacAuthorization(this IServiceCollection services)
    {
        // Custom handler for role-level-based authorization
        services.AddSingleton<IAuthorizationHandler, RbacAuthorizationHandler>();

        services.AddAuthorizationBuilder()
            .AddPolicy(RbacPolicies.RequireAdmin, p =>
                p.RequireAuthenticatedUser()
                    .AddRequirements(new RbacRequirement(RbacRoleLevel.Admin)))
            .AddPolicy(RbacPolicies.RequireSupervisor, p =>
                p.RequireAuthenticatedUser()
                    .AddRequirements(new RbacRequirement(RbacRoleLevel.Supervisor)))
            .AddPolicy(RbacPolicies.RequireOperator, p =>
                p.RequireAuthenticatedUser()
                    .AddRequirements(new RbacRequirement(RbacRoleLevel.Operator)))
            .AddPolicy(RbacPolicies.RequireViewer, p =>
                p.RequireAuthenticatedUser()
                    .AddRequirements(new RbacRequirement(RbacRoleLevel.Viewer)));

        return services;
    }
}

/// <summary>
/// Provides AOT-compatible role checking for minimal API endpoint filters.
///
/// Usage in an endpoint group:
/// <code>
/// var admin = app.MapGroup("/api/admin").RequireAuthorization(RbacPolicies.RequireAdmin);
/// </code>
///
/// Or inline in a handler:
/// <code>
/// if (!context.User.IsInRole(RbacRoles.Admin)) return Results.Forbid();
/// </code>
/// </summary>
public static class RbacEndpointFilters
{
    /// <summary>
    /// Adds <c>RequireAuthorization</c> with the specified policy to all
    /// endpoints registered on this group builder.
    /// </summary>
    public static RouteHandlerBuilder RequireRbac(this RouteHandlerBuilder builder, string policyName)
    {
        return builder.RequireAuthorization(policyName);
    }
}
