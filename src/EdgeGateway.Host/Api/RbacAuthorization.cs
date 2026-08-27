using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Api;

public enum RbacRoleLevel : int
{
    Invalid = -1,
    Viewer = 0,
    Operator = 100,
    Supervisor = 200,
    Admin = 300
}

public static class RbacRoles
{
    public const string Admin = "admin";
    public const string Supervisor = "supervisor";
    public const string Operator = "operator";
    public const string Viewer = "viewer";

    public static RbacRoleLevel ToLevel(string? role) => role?.Trim().ToLowerInvariant() switch
    {
        Admin => RbacRoleLevel.Admin,
        Supervisor => RbacRoleLevel.Supervisor,
        Operator => RbacRoleLevel.Operator,
        Viewer => RbacRoleLevel.Viewer,
        _ => RbacRoleLevel.Invalid
    };

    public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
    {
        Admin, Supervisor, Operator, Viewer
    };
}

public static class RbacPolicies
{
    public const string RequireAdmin = "RequireAdmin";
    public const string RequireSupervisor = "RequireSupervisor";
    public const string RequireOperator = "RequireOperator";
    public const string RequireViewer = "RequireViewer";
}

public sealed class RbacRequirement(RbacRoleLevel minimumLevel) : IAuthorizationRequirement
{
    public RbacRoleLevel MinimumLevel { get; } = minimumLevel;
}

public sealed class RbacAuthorizationHandler : AuthorizationHandler<RbacRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, RbacRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            var role = context.User.FindFirstValue("role") ?? context.User.FindFirstValue(ClaimTypes.Role);
            if (RbacRoles.ToLevel(role) >= requirement.MinimumLevel)
                context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}

/// <summary>
/// Native ASP.NET authorization policy for the complete HTTP API. This replaces the
/// old middleware that independently parsed and validated JWTs. Authentication now has
/// one source of truth: JwtBearerHandler configured in Program.cs.
/// </summary>
public sealed class ApiAccessRequirement : IAuthorizationRequirement;

public static class ApiAccessPolicy
{
    public static RbacRoleLevel? MinimumRoleFor(string method, PathString path)
    {
        var segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments is not { Length: >= 2 } || !segments[0].Equals("api", StringComparison.OrdinalIgnoreCase))
            return null;

        var resource = segments[1];
        var mutation = HttpMethods.IsPost(method) || HttpMethods.IsPut(method)
            || HttpMethods.IsDelete(method) || HttpMethods.IsPatch(method);

        // Authentication itself must remain reachable without a bearer token.
        // Every other /api route is authenticated by default below.
        if (resource.Equals("auth", StringComparison.OrdinalIgnoreCase)
            && HttpMethods.IsPost(method) && segments.Length == 3
            && segments[2].Equals("login", StringComparison.OrdinalIgnoreCase))
            return null;

        if (resource.Equals("private", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Viewer;
        if (resource.Equals("admin", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Admin;

        if (resource.Equals("tags", StringComparison.OrdinalIgnoreCase))
        {
            if (HttpMethods.IsGet(method) && segments.Length >= 3
                && segments[2].Equals("write-logs", StringComparison.OrdinalIgnoreCase))
                return RbacRoleLevel.Supervisor;

            if (HttpMethods.IsGet(method) && segments.Length == 5
                && segments[2].Equals("export", StringComparison.OrdinalIgnoreCase)
                && segments[3].Equals("history", StringComparison.OrdinalIgnoreCase)
                && segments[4].Equals("raw", StringComparison.OrdinalIgnoreCase))
                return RbacRoleLevel.Supervisor;

            if (HttpMethods.IsPost(method) && segments.Length == 4
                && long.TryParse(segments[2], out _)
                && (segments[3].Equals("write", StringComparison.OrdinalIgnoreCase)
                    || segments[3].Equals("select", StringComparison.OrdinalIgnoreCase)))
                return RbacRoleLevel.Operator;

            if (mutation) return RbacRoleLevel.Supervisor;
        }

        if (resource.Equals("layouts", StringComparison.OrdinalIgnoreCase) && mutation) return RbacRoleLevel.Admin;
        if (resource.Equals("config", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
        if (resource.Equals("adapters", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
        if (resource.Equals("migrations", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
        if (resource.Equals("smtp", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
        if (resource.Equals("ai", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
        if (resource.Equals("alarm-rules", StringComparison.OrdinalIgnoreCase)) return mutation ? RbacRoleLevel.Supervisor : RbacRoleLevel.Viewer;
        if (resource.Equals("alarm-events", StringComparison.OrdinalIgnoreCase)) return mutation ? RbacRoleLevel.Operator : RbacRoleLevel.Viewer;
        if (resource.Equals("alarms", StringComparison.OrdinalIgnoreCase) && !mutation) return RbacRoleLevel.Viewer;
        if (resource.Equals("alarms", StringComparison.OrdinalIgnoreCase) && mutation)
        {
            if (segments.Length >= 3 && segments[2].Equals("definitions", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
            if (segments.Length >= 3 && segments[2].Equals("suppressions", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Supervisor;
            return RbacRoleLevel.Operator;
        }
        if (resource.Equals("kiosk-configs", StringComparison.OrdinalIgnoreCase) && mutation) return RbacRoleLevel.Admin;
        if (resource.Equals("workorders", StringComparison.OrdinalIgnoreCase))
            return HttpMethods.IsDelete(method) ? RbacRoleLevel.Supervisor : RbacRoleLevel.Operator;
        if (resource.Equals("notifications", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Viewer;
        if (resource.Equals("users", StringComparison.OrdinalIgnoreCase)) return RbacRoleLevel.Viewer;

        // Secure by default:
        //   * new read-only API endpoints require an authenticated Viewer
        //   * new side-effecting endpoints require Supervisor
        // This prevents a forgotten RBAC classification from exposing process data.
        return mutation ? RbacRoleLevel.Supervisor : RbacRoleLevel.Viewer;
    }
}

public sealed class ApiAccessAuthorizationHandler : AuthorizationHandler<ApiAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ApiAccessRequirement requirement)
    {
        if (context.Resource is not HttpContext http)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        var minimum = ApiAccessPolicy.MinimumRoleFor(http.Request.Method, http.Request.Path);
        if (minimum is null)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        if (context.User.Identity?.IsAuthenticated != true) return Task.CompletedTask;
        var role = context.User.FindFirstValue("role") ?? context.User.FindFirstValue(ClaimTypes.Role);
        if (RbacRoles.ToLevel(role) >= minimum.Value) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class RbacServiceCollectionExtensions
{
    public static IServiceCollection AddRbacAuthorization(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, RbacAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, ApiAccessAuthorizationHandler>();

        services.AddAuthorization(options =>
        {
            options.AddPolicy(RbacPolicies.RequireAdmin, p => p.RequireAuthenticatedUser().AddRequirements(new RbacRequirement(RbacRoleLevel.Admin)));
            options.AddPolicy(RbacPolicies.RequireSupervisor, p => p.RequireAuthenticatedUser().AddRequirements(new RbacRequirement(RbacRoleLevel.Supervisor)));
            options.AddPolicy(RbacPolicies.RequireOperator, p => p.RequireAuthenticatedUser().AddRequirements(new RbacRequirement(RbacRoleLevel.Operator)));
            options.AddPolicy(RbacPolicies.RequireViewer, p => p.RequireAuthenticatedUser().AddRequirements(new RbacRequirement(RbacRoleLevel.Viewer)));
            options.FallbackPolicy = new AuthorizationPolicyBuilder().AddRequirements(new ApiAccessRequirement()).Build();
        });
        return services;
    }
}
