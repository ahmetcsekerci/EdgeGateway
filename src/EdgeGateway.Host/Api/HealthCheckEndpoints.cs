using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Config;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EdgeGateway.Host.Api;

/// <summary>
/// ASP.NET Health Check endpoints for Kubernetes / Docker orchestrator probes.
/// Implements the standard startup / liveness / readiness pattern.
/// </summary>
public static class HealthCheckEndpoints
{
    /// <summary>Registers /health/startup, /health/live, /health/ready.</summary>
    public static void MapHealthChecks(this WebApplication app)
    {
        app.MapGet("/health/startup", Startup);
        app.MapGet("/health/live", Liveness);
        app.MapGet("/health/ready", Readiness);
    }

    /// <summary>
    /// Startup probe: signals the orchestrator that the application process
    /// has started. Returns 200 once the host is ready to receive requests.
    /// </summary>
    private static IResult Startup()
    {
        return Results.Ok(new HealthProbeResponse
        {
            Status = "Started",
            Probe = "startup",
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
    }

    /// <summary>
    /// Liveness probe: signals whether the process is alive. Lightweight —
    /// returns 200 as long as the application is responding. No dependency
    /// checks; if this fails the orchestrator restarts the container.
    /// </summary>
    private static IResult Liveness()
    {
        return Results.Ok(new HealthProbeResponse
        {
            Status = "Alive",
            Probe = "liveness",
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
    }

    /// <summary>
    /// Readiness probe: signals whether the application can serve traffic.
    /// Checks critical dependencies — SQLite connectivity and disk health.
    /// If this fails, the orchestrator stops sending traffic but does NOT
    /// restart the container (unlike liveness).
    /// </summary>
    private static async Task<IResult> Readiness(
        ISqliteConnectionFactory db,
        IDiskMonitor disk,
        RuntimeConfig config,
        IGatewayLeadership leadership,
        CancellationToken ct)
    {
        var checks = new List<HealthCheckDetail>();

        checks.Add(new HealthCheckDetail
        {
            Name = "ha-leadership",
            Status = leadership.IsReady && leadership.IsLeader ? "Healthy" : "Unhealthy",
            Error = leadership.IsReady && leadership.IsLeader
                ? null
                : leadership.IsReady
                    ? $"Instance is passive; active leader is {leadership.LeaderInstanceId ?? "unknown"}."
                    : "Leadership election has not completed.",
        });

        // SQLite connectivity check
        try
        {
            using var conn = db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1";
            await cmd.ExecuteNonQueryAsync(ct);
            checks.Add(new HealthCheckDetail { Name = "sqlite", Status = "Healthy" });
        }
        catch (Exception ex)
        {
            checks.Add(new HealthCheckDetail
            {
                Name = "sqlite",
                Status = "Unhealthy",
                Error = ex.Message
            });
        }

        // Disk health check (fail if >= 99% full)
        try
        {
            var diskPct = await disk.GetUsagePercentageAsync(config.PurgeDiskPath, ct);
            if (diskPct >= 99.0)
            {
                checks.Add(new HealthCheckDetail
                {
                    Name = "disk",
                    Status = "Unhealthy",
                    Error = $"Disk usage at {diskPct:F1}% (threshold: 99%)"
                });
            }
            else
            {
                checks.Add(new HealthCheckDetail
                {
                    Name = "disk",
                    Status = "Healthy",
                    Metadata = new Dictionary<string, object>
                    {
                        ["usagePercent"] = diskPct,
                        ["path"] = config.PurgeDiskPath
                    }
                });
            }
        }
        catch (Exception ex)
        {
            checks.Add(new HealthCheckDetail
            {
                Name = "disk",
                Status = "Unhealthy",
                Error = ex.Message
            });
        }

        var isReady = checks.TrueForAll(c => c.Status == "Healthy");
        var statusCode = isReady ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;

        return Results.Json(new HealthProbeResponse
        {
            Status = isReady ? "Ready" : "NotReady",
            Probe = "readiness",
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Checks = checks
        }, statusCode: statusCode);
    }
}

/// <summary>Standardised health probe response payload.</summary>
public sealed class HealthProbeResponse
{
    public string Status { get; set; } = string.Empty;
    public string Probe { get; set; } = string.Empty;
    public long Timestamp { get; set; }
    public List<HealthCheckDetail>? Checks { get; set; }
}

/// <summary>Individual dependency check result.</summary>
public sealed class HealthCheckDetail
{
    public string Name { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Error { get; set; }
    public Dictionary<string, object>? Metadata { get; set; }
}
