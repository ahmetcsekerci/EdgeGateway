namespace EdgeGateway.Host.Api;

public static class DiagnosticsEndpoints
{
    public static void MapDiagnosticsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/diagnostics", (DiagnosticsService diagnostics) =>
                Results.Ok(diagnostics.Capture()))
            .RequireAuthorization(RbacPolicies.RequireSupervisor);
    }
}
