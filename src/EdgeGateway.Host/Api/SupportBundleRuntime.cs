using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Diagnostics;
using EdgeGateway.Host.Deployment;
using EdgeGateway.Host.Modules;
using Microsoft.AspNetCore.Http.Json;

namespace EdgeGateway.Host.Api;

public sealed class SupportBundleService(
    IConfiguration configuration,
    DiagnosticsService diagnostics,
    IAdapterInstanceRepository adapters,
    ITagRepository tags,
    IDataRouteRepository routes,
    IIndustrialAssetRepository assets,
    IIncidentRepository incidents,
    ModuleCatalog modules,
    TimeProvider timeProvider)
{
    private const long MaximumBundleBytes = 25L * 1024 * 1024;

    public async Task<GeneratedSupportBundle> CreateAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var root = ReleaseStateBootstrap.ResolveStateRoot(configuration);
        var outputDirectory = Path.Combine(root, "support-bundles", "tmp");
        Directory.CreateDirectory(outputDirectory);
        var fileName = $"edgegateway-support-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip";
        var outputPath = Path.Combine(outputDirectory, fileName);

        try
        {
            var diagnosticSnapshot = diagnostics.Capture();
            var adapterTask = adapters.GetAllAsync(cancellationToken);
            var tagTask = tags.GetAllAsync(cancellationToken);
            var routeTask = routes.ListAsync(cancellationToken);
            var siteTask = assets.ListSitesAsync(cancellationToken);
            var assetTask = assets.ListAssetsAsync(ct: cancellationToken);
            var deviceTask = assets.ListDevicesAsync(ct: cancellationToken);
            var incidentTask = incidents.GetAllAsync(ct: cancellationToken);
            await Task.WhenAll(adapterTask, tagTask, routeTask, siteTask, assetTask, deviceTask, incidentTask);

            var inventory = new SupportInventorySummary(
                adapterTask.Result.Count,
                tagTask.Result.Count,
                routeTask.Result.Count,
                siteTask.Result.Count,
                assetTask.Result.Count,
                deviceTask.Result.Count,
                incidentTask.Result.Count,
                diagnosticSnapshot.ActiveAlarmCount);

            var moduleSummary = modules.OrderedModules()
                .Select(module => new SupportModuleSummary(
                    module.Id,
                    module.Capability,
                    module.Plane.ToString(),
                    module.Dependencies.ToArray()))
                .ToList();

            var policy = new SupportBundlePolicySummary(
                DatabaseIncluded: false,
                HistorianValuesIncluded: false,
                UserCredentialsIncluded: false,
                PrivateKeysIncluded: false,
                RawSecretsIncluded: false,
                MaximumLogLines: 2_000,
                Note: "This bundle contains redacted diagnostics and inventory metadata only. Raw process history and credential material are intentionally excluded.");

            var extraJson = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["diagnostics/runtime.json"] = JsonSerializer.Serialize(diagnosticSnapshot, SupportBundleHostJsonContext.Default.DiagnosticsSnapshot),
                ["inventory/summary.json"] = JsonSerializer.Serialize(inventory, SupportBundleHostJsonContext.Default.SupportInventorySummary),
                ["modules/catalog.json"] = JsonSerializer.Serialize(moduleSummary, SupportBundleHostJsonContext.Default.ListSupportModuleSummary),
                ["support-policy.json"] = JsonSerializer.Serialize(policy, SupportBundleHostJsonContext.Default.SupportBundlePolicySummary),
            };

            var report = await SupportBundleGenerator.CreateAsync(
                outputPath,
                new SupportBundleInput(
                    BuildMetadata(now),
                    configuration.AsEnumerable().OrderBy(pair => pair.Key, StringComparer.Ordinal),
                    ReadBoundedLogLines(root),
                    extraJson),
                cancellationToken);

            var info = new FileInfo(report.Path);
            if (info.Length > MaximumBundleBytes)
                throw new InvalidDataException($"Generated support bundle exceeds the {MaximumBundleBytes / 1024 / 1024} MB safety limit.");

            return new GeneratedSupportBundle(
                report.Path,
                fileName,
                info.Length,
                report.CreatedAt,
                report.Entries);
        }
        catch
        {
            TryDelete(outputPath);
            throw;
        }
    }

    private static BuildMetadata BuildMetadata(DateTimeOffset fallbackBuiltAt)
    {
        var release = ReleaseCatalog.Current;
        var assembly = typeof(SupportBundleService).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var commit = Environment.GetEnvironmentVariable("EDGE_BUILD_COMMIT") ?? ExtractCommit(informational) ?? "unknown";
        DateTimeOffset builtAt;
        try
        {
            var location = assembly.Location;
            builtAt = string.IsNullOrWhiteSpace(location) || !File.Exists(location)
                ? fallbackBuiltAt
                : new DateTimeOffset(File.GetLastWriteTimeUtc(location), TimeSpan.Zero);
        }
        catch
        {
            builtAt = fallbackBuiltAt;
        }

        return new BuildMetadata(
            $"{release.ProductMajor}.{release.ProductMinor}",
            commit,
            builtAt,
            release.SchemaVersion);
    }

    private static string? ExtractCommit(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational)) return null;
        var plus = informational.IndexOf('+');
        return plus >= 0 && plus + 1 < informational.Length ? informational[(plus + 1)..] : null;
    }

    private static IEnumerable<string> ReadBoundedLogLines(string dataRoot)
    {
        var logRoot = Path.GetFullPath(Path.Combine(dataRoot, "logs"));
        if (!Directory.Exists(logRoot))
            return ["No persisted application log files exist under the configured data-root logs directory. Container stdout/stderr is intentionally not scraped by the support-bundle endpoint."];

        var rootPrefix = logRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(logRoot, "*", SearchOption.TopDirectoryOnly)
            .Where(path => path.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".ndjson", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFullPath)
            .Where(path => path.StartsWith(rootPrefix, StringComparison.Ordinal))
            .OrderByDescending(path => File.GetLastWriteTimeUtc(path))
            .Take(2)
            .ToList();

        if (files.Count == 0)
            return ["No supported persisted log files were found under the configured data-root logs directory."];

        var lines = new List<string>(2_000);
        foreach (var file in files)
        {
            try
            {
                var tail = File.ReadLines(file).TakeLast(1_000);
                lines.Add($"--- {Path.GetFileName(file)} ---");
                lines.AddRange(tail);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lines.Add($"--- {Path.GetFileName(file)} could not be read ---");
            }
        }
        return lines.TakeLast(2_000).ToArray();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}

public sealed record SupportInventorySummary(
    int AdapterCount,
    int TagCount,
    int DataRouteCount,
    int SiteCount,
    int AssetCount,
    int DeviceCount,
    int IncidentCount,
    long ActiveAlarmCount);

public sealed record SupportModuleSummary(
    string Id,
    string Capability,
    string Plane,
    IReadOnlyList<string> Dependencies);

public sealed record SupportBundlePolicySummary(
    bool DatabaseIncluded,
    bool HistorianValuesIncluded,
    bool UserCredentialsIncluded,
    bool PrivateKeysIncluded,
    bool RawSecretsIncluded,
    int MaximumLogLines,
    string Note);

public sealed record GeneratedSupportBundle(
    string Path,
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> Entries);

public static class SupportBundleEndpoints
{
    public static void MapSupportBundleEndpoints(this WebApplication app)
    {
        app.MapPost("/api/admin/support-bundle", Create)
            .RequireAuthorization(RbacPolicies.RequireAdmin);
    }

    private static async Task<IResult> Create(
        HttpContext http,
        SupportBundleService service,
        CancellationToken cancellationToken)
    {
        try
        {
            var bundle = await service.CreateAsync(cancellationToken);
            http.Response.OnCompleted(() =>
            {
                try { if (File.Exists(bundle.Path)) File.Delete(bundle.Path); }
                catch { }
                return Task.CompletedTask;
            });
            return Results.File(
                bundle.Path,
                "application/zip",
                bundle.FileName,
                enableRangeProcessing: false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Results.Problem(
                title: "Support bundle generation failed",
                detail: ex.Message,
                statusCode: StatusCodes.Status500InternalServerError);
        }
    }
}

public static class SupportBundleRuntimeRegistration
{
    public static IServiceCollection AddSupportBundleRuntime(this IServiceCollection services)
    {
        services.AddSingleton<SupportBundleService>();
        services.Configure<JsonOptions>(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, SupportBundleHostJsonContext.Default));
        return services;
    }

    public static WebApplication MapSupportBundleRuntime(this WebApplication app)
    {
        app.MapSupportBundleEndpoints();
        return app;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DiagnosticsSnapshot))]
[JsonSerializable(typeof(SupportInventorySummary))]
[JsonSerializable(typeof(SupportModuleSummary))]
[JsonSerializable(typeof(List<SupportModuleSummary>))]
[JsonSerializable(typeof(SupportBundlePolicySummary))]
internal sealed partial class SupportBundleHostJsonContext : JsonSerializerContext;
