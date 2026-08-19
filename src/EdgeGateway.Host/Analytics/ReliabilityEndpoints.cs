using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Analytics;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Analytics;

public sealed class ReliabilityService(
    IIncidentRepository incidents,
    TimeProvider timeProvider)
{
    public async Task<ReliabilityReport> GetAsync(
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? assetId,
        int maximumRecords,
        CancellationToken cancellationToken)
    {
        if (maximumRecords is < 1 or > 100_000)
            throw new ArgumentOutOfRangeException(nameof(maximumRecords), "maximumRecords must be between 1 and 100000.");

        var end = to ?? timeProvider.GetUtcNow();
        var start = from ?? end.AddDays(-30);
        if (end <= start) throw new ArgumentException("End must follow start.");
        if (end - start > TimeSpan.FromDays(366))
            throw new ArgumentException("Reliability window may not exceed 366 days.");

        var source = await incidents.GetAllAsync(
            assetId: string.IsNullOrWhiteSpace(assetId) ? null : assetId.Trim(),
            ct: cancellationToken);

        return ReliabilityAnalytics.Calculate(source, start, end, maximumRecords);
    }
}

public static class ReliabilityEndpoints
{
    public static void MapReliabilityEndpoints(this WebApplication app)
    {
        app.MapGet("/api/reliability", GetReliability)
            .RequireAuthorization(RbacPolicies.RequireViewer);
    }

    private static async Task<IResult> GetReliability(
        ReliabilityService service,
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? assetId,
        int? maximumRecords,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await service.GetAsync(
                from,
                to,
                assetId,
                maximumRecords ?? 10_000,
                cancellationToken));
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ReliabilityReport))]
[JsonSerializable(typeof(ReliabilityMetric))]
[JsonSerializable(typeof(MetricCoverage))]
[JsonSerializable(typeof(ParetoItem))]
[JsonSerializable(typeof(AssetReliabilityItem))]
internal sealed partial class ReliabilityJsonContext : JsonSerializerContext;
