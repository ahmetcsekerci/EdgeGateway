using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Yönetim/izleme REST API uç noktaları. Native AOT uyumlu source-generated
/// JSON bağlamını (<see cref="EdgeJsonContext"/>) kullanır.
/// </summary>
public static class ApiEndpoints
{
    /// <summary>Ağ geçidi REST API uç noktalarını uygulamaya ekler.</summary>
    public static void MapEdgeGatewayApi(this WebApplication app)
    {
        var tags = app.MapGroup("/api/tags");
        tags.MapGet("/", GetAllTags);
        tags.MapGet("/{id:long}", GetTagById);
        tags.MapPost("/", AddTag);
        tags.MapPut("/{id:long}", UpdateTag);
        tags.MapDelete("/{id:long}", DeleteTag);
        tags.MapPost("/import", ImportTags);
        tags.MapPost("/discover", DiscoverTags);
        tags.MapGet("/discover/progress", DiscoveryProgress);
        tags.MapPost("/discover/import", ImportDiscoveredTags);

        var monitoring = app.MapGroup("/api/monitoring");
        monitoring.MapGet("/snapshots", GetSnapshots);
        monitoring.MapGet("/series/{tagId}", GetSeries);
        monitoring.MapGet("/status", GetStatus);

        var config = app.MapGroup("/api/config");
        config.MapGet("/", GetConfig);
        config.MapPut("/", UpdateConfig);

        var alarms = app.MapGroup("/api/alarms");
        alarms.MapGet("/rules", GetAllAlarmRules);
        alarms.MapGet("/rules/{id:long}", GetAlarmRuleById);
        alarms.MapPost("/rules", AddAlarmRule);
        alarms.MapPut("/rules/{id:long}", UpdateAlarmRule);
        alarms.MapDelete("/rules/{id:long}", DeleteAlarmRule);
        alarms.MapGet("/active", GetActiveAlarms);
        alarms.MapGet("/history", GetAlarmHistory);
        alarms.MapGet("/{id:long}", GetAlarmById);
        alarms.MapPost("/{id:long}/acknowledge", AcknowledgeAlarm);

        // KPI endpoints for executive dashboard (public, no auth required)
        var kpi = app.MapGroup("/api/kpi");
        kpi.MapGet("/oee", GetOeeSnapshot);
        kpi.MapGet("/energy", GetEnergySnapshot);

        // Auth endpoint — JWT token generation
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", Login);

        // Private dashboard endpoints (JWT protected via JwtAuthMiddleware)
        var privateDashboard = app.MapGroup("/api/private/dashboard");
        privateDashboard.MapGet("/summary", GetDashboardSummary);
        privateDashboard.MapGet("/kpi/oee", GetOeeSnapshot);
        privateDashboard.MapGet("/kpi/energy", GetEnergySnapshot);
        privateDashboard.MapGet("/alarms/active", GetActiveAlarms);
        privateDashboard.MapGet("/alarms/summary", GetAlarmSummaryEndpoint);

        // Private admin endpoints
        var privateAdmin = app.MapGroup("/api/private/admin");
        privateAdmin.MapGet("/config", GetConfig);
        privateAdmin.MapPut("/config", UpdateConfig);

        // Health / readiness probes (K8s / Docker orchestrator)
        app.MapGet("/health", Health);
        app.MapGet("/ready", Ready);
    }

    // ---------------------------------------------------------------- Tags

    private static async Task<IResult> GetAllTags(ITagRepository repo, CancellationToken ct)
    {
        var tags = await repo.GetAllAsync(ct);
        return Results.Ok(tags.ToList());
    }

    private static async Task<IResult> GetTagById(ITagRepository repo, long id, CancellationToken ct)
    {
        var tag = await repo.GetByIdAsync(id, ct);
        return tag is null ? Results.NotFound() : Results.Ok(tag);
    }

    private static async Task<IResult> AddTag(ITagRepository repo, TagDefinition tag, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tag.TagId))
        {
            return Results.BadRequest("TagId zorunludur.");
        }

        var existing = await repo.GetByTagIdAsync(tag.TagId, ct);
        if (existing is not null)
        {
            return Results.Conflict("Bu TagId zaten mevcut.");
        }

        var id = await repo.AddAsync(tag, ct);
        return Results.Created($"/api/tags/{id}", tag);
    }

    private static async Task<IResult> UpdateTag(ITagRepository repo, long id, TagDefinition tag, CancellationToken ct)
    {
        var existing = await repo.GetByIdAsync(id, ct);
        if (existing is null)
        {
            return Results.NotFound();
        }

        tag.Id = id;
        var ok = await repo.UpdateAsync(tag, ct);
        return ok ? Results.Ok(tag) : Results.NotFound();
    }

    private static async Task<IResult> DeleteTag(ITagRepository repo, long id, CancellationToken ct)
    {
        var ok = await repo.DeleteAsync(id, ct);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> ImportTags(ITagRepository repo, ImportTagsRequest request, CancellationToken ct)
    {
        if (request.Tags.Count == 0)
        {
            return Results.BadRequest("En az bir etiket gönderilmelidir.");
        }

        var count = await repo.BulkUpsertAsync(request.Tags, ct);
        return Results.Ok(count);
    }

    // ------------------------------------------------------------ Discovery

    private static async Task<IResult> DiscoverTags(
        IDiscoveryScanner scanner,
        DiscoveryRequest request,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.AdapterType))
        {
            return Results.BadRequest("AdapterType zorunludur.");
        }

        var logger = loggerFactory.CreateLogger("EdgeGateway.Api.Discovery");
        logger.LogInformation(
            "Tag discovery requested: adapterType={AdapterType}, connectionString={ConnectionString}",
            request.AdapterType,
            request.ConnectionString ?? "(default)");

        var tags = await scanner.DiscoverAsync(request.AdapterType, request.ConnectionString ?? "", ct);

        logger.LogInformation(
            "Tag discovery completed: {TagCount} tags found, errors={ErrorCount}",
            tags.Count,
            scanner.CurrentProgress.Errors);

        return Results.Ok(new DiscoveryResponse
        {
            Tags = tags,
            Progress = scanner.CurrentProgress
        });
    }

    private static IResult DiscoveryProgress(IDiscoveryScanner scanner)
    {
        return Results.Ok(scanner.CurrentProgress);
    }

    private static async Task<IResult> ImportDiscoveredTags(
        IDiscoveryScanner scanner,
        ITagRepository repo,
        ImportTagsRequest request,
        CancellationToken ct)
    {
        if (request.Tags.Count == 0)
        {
            return Results.BadRequest("En az bir etiket gönderilmelidir.");
        }

        var count = await scanner.ImportDiscoveredAsync(request.Tags, repo, ct);
        return Results.Ok(new { Imported = count });
    }

    // ---------------------------------------------------------- Monitoring

    private static async Task<IResult> GetSnapshots(IMonitoringService monitoring, IngestionWorker worker, CancellationToken ct)
    {
        var snapshots = (await monitoring.GetLatestSnapshotsAsync(ct)).ToList();

        // Henüz veritabanına yazılmamış (kanalda bekleyen) canlı değerlerle birleştir.
        var liveValues = worker.GetLastKnownValues().ToDictionary(v => v.TagId, v => v);
        foreach (var snapshot in snapshots)
        {
            if (liveValues.TryGetValue(snapshot.TagId, out var live))
            {
                snapshot.Value = live.Value;
                snapshot.Timestamp = live.Timestamp;
                snapshot.Quality = live.Quality;
            }
        }

        return Results.Ok(snapshots);
    }

    private static async Task<IResult> GetSeries(IMonitoringService monitoring, string tagId, int? limit, CancellationToken ct)
    {
        var points = await monitoring.GetSeriesAsync(tagId, limit ?? 1000, ct);
        return Results.Ok(points.ToList());
    }

    private static async Task<IResult> GetStatus(
        IMonitoringService monitoring,
        IngestionWorker worker,
        PurgeBackgroundService purge,
        IDiskMonitor diskMonitor,
        RuntimeConfig config,
        CancellationToken ct)
    {
        var status = await monitoring.GetGatewayStatusAsync(ct);
        status.PendingChannelItems = worker.PendingCount;
        status.ChannelCapacity = worker.Capacity;
        status.DiskUsagePercent = await diskMonitor.GetUsagePercentageAsync(config.PurgeDiskPath, ct);
        status.LastPurgeRun = purge.LastRunAt;
        status.LastPurgeDeletedRows = purge.LastDeletedRows;
        status.LastPurgeRule = purge.LastRule;
        return Results.Ok(status);
    }

    // ---------------------------------------------------------------- Alarms

    private static async Task<IResult> GetAllAlarmRules(IAlarmEngine engine, CancellationToken ct)
    {
        var rules = await engine.GetAllRulesAsync(ct);
        return Results.Ok(rules);
    }

    private static async Task<IResult> GetAlarmRuleById(IAlarmEngine engine, long id, CancellationToken ct)
    {
        var rule = await engine.GetRuleByIdAsync(id, ct);
        return rule is null ? Results.NotFound() : Results.Ok(rule);
    }

    private static async Task<IResult> AddAlarmRule(IAlarmEngine engine, AlarmRule rule, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rule.TagId) || string.IsNullOrWhiteSpace(rule.Name))
        {
            return Results.BadRequest("TagId ve Name zorunludur.");
        }
        var id = await engine.AddRuleAsync(rule, ct);
        return Results.Created($"/api/alarms/rules/{id}", rule);
    }

    private static async Task<IResult> UpdateAlarmRule(IAlarmEngine engine, long id, AlarmRule rule, CancellationToken ct)
    {
        rule.Id = id;
        var ok = await engine.UpdateRuleAsync(rule, ct);
        return ok ? Results.Ok(rule) : Results.NotFound();
    }

    private static async Task<IResult> DeleteAlarmRule(IAlarmEngine engine, long id, CancellationToken ct)
    {
        var ok = await engine.DeleteRuleAsync(id, ct);
        return ok ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> GetActiveAlarms(IAlarmEngine engine, CancellationToken ct)
    {
        var alarms = await engine.GetActiveAlarmsAsync(ct);
        return Results.Ok(alarms);
    }

    private static async Task<IResult> GetAlarmHistory(IAlarmEngine engine, int? limit, CancellationToken ct)
    {
        var alarms = await engine.GetAlarmHistoryAsync(limit ?? 100, ct);
        return Results.Ok(alarms);
    }

    private static async Task<IResult> GetAlarmById(IAlarmEngine engine, long id, CancellationToken ct)
    {
        var alarm = await engine.GetAlarmByIdAsync(id, ct);
        return alarm is null ? Results.NotFound() : Results.Ok(alarm);
    }

    private static async Task<IResult> AcknowledgeAlarm(IAlarmEngine engine, long id, AcknowledgeRequest? request, CancellationToken ct)
    {
        var ok = await engine.AcknowledgeAlarmAsync(id, request?.AcknowledgedBy, ct);
        return ok ? Results.Ok() : Results.NotFound();
    }

    // ---------------------------------------------------------------- KPI

    private static async Task<IResult> GetOeeSnapshot(IOeeEngine oeeEngine, CancellationToken ct)
    {
        var snapshot = await oeeEngine.CalculateAsync(ct: ct);
        return Results.Ok(snapshot);
    }

    private static async Task<IResult> GetEnergySnapshot(IEnergyEngine energyEngine, CancellationToken ct)
    {
        var snapshot = await energyEngine.CalculateAsync(ct: ct);
        return Results.Ok(snapshot);
    }

    // ---------------------------------------------------------------- Config

    private static IResult GetConfig(RuntimeConfig config) => Results.Ok(config);

    private static IResult UpdateConfig(RuntimeConfig config, ITagFilter tagFilter, RuntimeConfig incoming)
    {
        // Deadband canlı uygulanır (singleton filtre örneği güncellenir).
        if (tagFilter is DeadbandFilter deadbandFilter && incoming.Deadband >= 0)
        {
            deadbandFilter.Deadband = incoming.Deadband;
        }

        config.Deadband = incoming.Deadband;
        config.MqttHost = incoming.MqttHost;
        config.MqttPort = incoming.MqttPort;
        config.MqttTopic = incoming.MqttTopic;
        config.PurgeCheckInterval = incoming.PurgeCheckInterval;
        config.PurgeDiskPath = incoming.PurgeDiskPath;
        config.PurgeMaxAgeDays = incoming.PurgeMaxAgeDays;

        RuntimeConfigStore.Save(config);
        return Results.Ok(config);
    }

    // --------------------------------------------------------------- Auth

    private static IResult Login(IConfiguration configuration, LoginRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.BadRequest(new { Error = "Username and password are required." });
        }

        var jwtSection = configuration.GetSection("Jwt");
        var secret = jwtSection.GetValue<string>("Secret") ?? "EdgeGateway-DefaultSecret-ChangeMe!";
        var issuer = jwtSection.GetValue<string>("Issuer") ?? "EdgeGateway";
        var audience = jwtSection.GetValue<string>("Audience") ?? "EdgeGatewayApi";

        // Validate credentials (hardcoded for edge devices, config-driven in production)
        var validUsername = jwtSection.GetValue<string>("Username") ?? "admin";
        var validPassword = jwtSection.GetValue<string>("Password") ?? "edgegateway";

        if (!string.Equals(request.Username, validUsername, StringComparison.Ordinal) ||
            !string.Equals(request.Password, validPassword, StringComparison.Ordinal))
        {
            return Results.Unauthorized();
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var signingCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new Claim[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, request.Username),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("role", "admin")
        };

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddHours(8),
            Issuer = issuer,
            Audience = audience,
            SigningCredentials = signingCredentials
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        var tokenString = tokenHandler.WriteToken(token);

        return Results.Ok(new
        {
            Token = tokenString,
            ExpiresAt = DateTime.UtcNow.AddHours(8),
            TokenType = "Bearer"
        });
    }

    // ------------------------------------------------ Private Dashboard

    private static async Task<IResult> GetDashboardSummary(
        IMonitoringService monitoring,
        IAlarmEngine alarmEngine,
        IngestionWorker worker,
        CancellationToken ct)
    {
        var status = await monitoring.GetGatewayStatusAsync(ct);
        var alarmSummary = await alarmEngine.GetAlarmSummaryAsync(ct);

        return Results.Ok(new DashboardSummaryResponse
        {
            GatewayHealth = "Healthy",
            ActiveTags = (int)status.ConfiguredTags,
            TotalRecords = status.SensorDataCount,
            ChannelQueueSize = worker.PendingCount,
            ActiveAlarmsCritical = alarmSummary.CriticalActive,
            ActiveAlarmsWarning = alarmSummary.WarningActive,
            TotalAlarmsToday = alarmSummary.TotalToday,
            DiskUsagePercent = status.DiskUsagePercent,
            Uptime = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        });
    }

    private static async Task<IResult> GetAlarmSummaryEndpoint(IAlarmEngine alarmEngine, CancellationToken ct)
    {
        var summary = await alarmEngine.GetAlarmSummaryAsync(ct);
        return Results.Ok(summary);
    }

    // --------------------------------------------------------------- Health

    private static IResult Health() => Results.Ok(new { Status = "Healthy", Timestamp = DateTime.UtcNow });

    private static async Task<IResult> Ready(ISqliteConnectionFactory db, IDiskMonitor disk, RuntimeConfig config, CancellationToken ct)
    {
        try
        {
            using var conn = db.CreateConnection();
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Tags";
            await cmd.ExecuteNonQueryAsync(ct);

            var diskPct = await disk.GetUsagePercentageAsync(config.PurgeDiskPath, ct);
            if (diskPct >= 99.0)
            {
                return Results.StatusCode(503);
            }

            return Results.Ok(new { Status = "Ready", Timestamp = DateTime.UtcNow });
        }
        catch
        {
            return Results.StatusCode(503);
        }
    }
}

// ----------------------------------------------------------- Request / Response DTOs

public sealed class ImportTagsRequest
{
    public List<TagDefinition> Tags { get; set; } = new();
}

public sealed class AcknowledgeRequest
{
    public string? AcknowledgedBy { get; set; }
}

public sealed class LoginRequest
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class DiscoveryRequest
{
    public string AdapterType { get; set; } = string.Empty;
    public string? ConnectionString { get; set; }
}

public sealed class DiscoveryResponse
{
    public IReadOnlyList<TagDefinition> Tags { get; set; } = Array.Empty<TagDefinition>();
    public DiscoveryProgress Progress { get; set; } = new();
}

public sealed class DashboardSummaryResponse
{
    public string GatewayHealth { get; set; } = string.Empty;
    public int ActiveTags { get; set; }
    public long TotalRecords { get; set; }
    public long ChannelQueueSize { get; set; }
    public int ActiveAlarmsCritical { get; set; }
    public int ActiveAlarmsWarning { get; set; }
    public int TotalAlarmsToday { get; set; }
    public double DiskUsagePercent { get; set; }
    public long Uptime { get; set; }
}