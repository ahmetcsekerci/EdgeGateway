using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Filters;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;
using EdgeGateway.Infrastructure.Retention;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
        tags.MapPost("/bulk-delete", BulkDeleteTags);
        tags.MapPost("/bulk-update", PreviewLegacyBulkUpdate);
        tags.MapPost("/import", PreviewLegacyJsonImport);
        tags.MapGet("/export/excel", ExportTagsToExcel);
        tags.MapGet("/template/excel", GetExcelTemplate);
        tags.MapPost("/import/excel", PreviewLegacyXlsxImport);
        tags.MapGet("/export/csv", ExportTagsToCsv);
        tags.MapGet("/template/csv", GetCsvTemplate);
        tags.MapPost("/import/csv", PreviewLegacyCsvImport);
        tags.MapGet("/export/history/raw", ExportRawHistoryCsv);
        tags.MapPost("/discover", DiscoverTags);
        tags.MapGet("/discover/progress", DiscoveryProgress);
        tags.MapPost("/discover/import", ImportDiscoveredTags);

        var monitoring = app.MapGroup("/api/monitoring");
        monitoring.MapGet("/snapshots", GetSnapshots);
        monitoring.MapGet("/series/{tagId}", GetSeries);
        monitoring.MapGet("/status", GetStatus);
        monitoring.MapGet("/sync", GetSyncHealth);

        var config = app.MapGroup("/api/config");
        config.MapGet("/", GetConfig);
        config.MapPut("/", UpdateConfig);
        config.MapGet("/purge", GetPurgeConfig);
        config.MapPut("/purge", UpdatePurgeConfig);
        config.MapPut("/deadband", UpdateDeadband);
        config.MapPut("/retention", UpdateRetention);
        config.MapGet("/demo-mode", (RuntimeConfig settings) => Results.Ok(new DemoModeDto { Enabled = settings.DemoMode }));
        config.MapPut("/demo-mode", UpdateDemoMode);


        // Executive dashboard KPI endpoints use the authenticated API fallback policy.
        var kpi = app.MapGroup("/api/kpi");
        kpi.MapGet("/oee", GetOeeSnapshot);
        kpi.MapGet("/energy", GetEnergySnapshot);

        // Auth endpoint — JWT token generation
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", Login);
        auth.MapGet("/demo-credentials", DemoAccess.Credentials).AllowAnonymous();

        // Private dashboard endpoints (protected by ASP.NET Core authorization policies)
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

    private static async Task<IResult> GetSyncHealth(SyncHealthService health, CancellationToken ct) =>
        Results.Ok(await health.GetAsync(ct));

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

    private static async Task<IResult> AddTag(
        ITagRepository repo,
        EdgeGateway.Host.Tags.TagEngineeringService engineering,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        AdapterTagSynchronizer synchronizer,
        HttpContext context,
        TagDefinition tag,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tag.TagId))
        {
            return Results.BadRequest("TagId zorunludur.");
        }

        // Hesaplanan etiketin ifadesi kaydetmeden ÖNCE doğrulanır; bozuk formül
        // veri hattında sessizce hata üretmemelidir.
        if (tag.IsCalculated)
        {
            var validation = EdgeGateway.Host.Scada.ExpressionEvaluator.Validate(tag.Expression);
            if (!validation.Success)
            {
                return Results.BadRequest(new ErrorResponse { Error = $"Geçersiz ifade: {validation.Error}" });
            }
        }

        var engineeringErrors = await engineering.ValidateAsync(tag, ct);
        if (engineeringErrors.Count > 0) return Results.BadRequest(new ErrorResponse { Error = string.Join("; ", engineeringErrors) });

        var existing = await repo.GetByTagIdAsync(tag.TagId, ct);
        if (existing is not null)
        {
            return Results.Conflict("Bu TagId zaten mevcut.");
        }

        var plan = await engineering.PlanAsync([tag], "manual", ct);
        await engineering.ApplyAsync(plan, context.User.Identity?.Name ?? "unknown", "Manual create", ct);
        var id = (await repo.GetByTagIdAsync(tag.TagId, ct))!.Id!.Value;

        await calculated.ReloadAsync(ct);
        if (!tag.IsCalculated) await synchronizer.SynchronizeAsync(ct);

        return Results.Created($"/api/tags/{id}", tag);
    }

    private static async Task<IResult> UpdateTag(
        ITagRepository repo,
        EdgeGateway.Host.Tags.TagEngineeringService engineering,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        AdapterTagSynchronizer synchronizer,
        HttpContext context,
        long id,
        TagDefinition tag,
        CancellationToken ct)
    {
        var existing = await repo.GetByIdAsync(id, ct);
        if (existing is null)
        {
            return Results.NotFound();
        }

        if (tag.IsCalculated)
        {
            var validation = EdgeGateway.Host.Scada.ExpressionEvaluator.Validate(tag.Expression);
            if (!validation.Success)
            {
                return Results.BadRequest(new ErrorResponse { Error = $"Geçersiz ifade: {validation.Error}" });
            }
        }

        tag.Id = id;
        var engineeringErrors = await engineering.ValidateAsync(tag, ct);
        if (engineeringErrors.Count > 0) return Results.BadRequest(new ErrorResponse { Error = string.Join("; ", engineeringErrors) });
        var plan = await engineering.PlanAsync([tag], "manual", ct);
        if (!plan.CanApply) return Results.Conflict(plan);
        await engineering.ApplyAsync(plan, context.User.Identity?.Name ?? "unknown", "Manual update", ct);

        await calculated.ReloadAsync(ct);
        if (!tag.IsCalculated) await synchronizer.SynchronizeAsync(ct);

        return Results.Ok(tag);
    }

    private static async Task<IResult> DeleteTag(
        EdgeGateway.Host.Tags.TagEngineeringService engineering,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        AdapterTagSynchronizer synchronizer,
        long id,
        CancellationToken ct)
    {
        try { await engineering.DeleteAsync(id, ct); }
        catch (EdgeGateway.Host.Tags.TagDependencyException ex) { return Results.Conflict(ex.Impact); }
        catch (KeyNotFoundException) { return Results.NotFound(); }

        await calculated.ReloadAsync(ct);
        await synchronizer.SynchronizeAsync(ct);
        return Results.NoContent();
    }

    /// <summary>
    /// POST /api/tags/bulk-delete — { "ids": [1, 2, 3] }
    /// Birden fazla etiketi tek istekte siler. Hesaplanan etiket önbelleği ve
    /// adaptör eşlemeleri, tüm silmeler bittikten SONRA yalnızca bir kez tazelenir.
    /// </summary>
    private static async Task<IResult> BulkDeleteTags(
        EdgeGateway.Host.Tags.TagEngineeringService engineering,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        AdapterTagSynchronizer synchronizer,
        BulkDeleteTagsRequest request,
        CancellationToken ct)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.BadRequest(new ErrorResponse { Error = "En az bir etiket kimliği gönderilmelidir." });
        }

        int deleted;
        try
        {
            deleted = await engineering.BulkDeleteAsync(request.Ids, ct);
        }
        catch (EdgeGateway.Host.Tags.TagDependencyException ex)
        {
            return Results.Conflict(ex.Impact);
        }

        // Toplu silme sonrası önbellek/eşlemeleri tek seferde tazele.
        await calculated.ReloadAsync(ct);
        await synchronizer.SynchronizeAsync(ct);

        return Results.Ok(new BulkDeleteResponse { Deleted = deleted, Requested = request.Ids.Count });
    }

    private static async Task<IResult> PreviewLegacyBulkUpdate(BulkUpdateTagsRequest request, EdgeGateway.Host.Tags.TagEngineeringService engineering, CancellationToken ct)
    { if (!string.IsNullOrWhiteSpace(request.AdapterInstance)) return Results.BadRequest(new ErrorResponse { Error = "Connection reassignment requires the Tag Engineering reviewed workflow." }); return Results.Ok(await engineering.PlanBulkAsync(new TagBulkPatch { Ids=request.Ids, Enabled=request.Enabled },ct)); }

    /// <summary>
    /// POST /api/tags/bulk-update — { "ids": [...], "enabled": true, "adapterInstance": "..." }
    /// Seçili etiketlere ortak alan değişikliği uygular (etkinleştir/pasifleştir ve/veya
    /// adaptör/cihaz yeniden atama). Yalnızca gönderilen alanlar değişir. Adaptör
    /// eşlemeleri tüm güncellemeler bittikten SONRA bir kez tazelenir. (Supervisor+)
    /// </summary>
    private static async Task<IResult> BulkUpdateTags(
        ITagRepository repo,
        AdapterTagSynchronizer synchronizer,
        BulkUpdateTagsRequest request,
        CancellationToken ct)
    {
        if (request.Ids is null || request.Ids.Count == 0)
        {
            return Results.BadRequest(new ErrorResponse { Error = "En az bir etiket kimliği gönderilmelidir." });
        }
        if (request.Enabled is null && string.IsNullOrWhiteSpace(request.AdapterInstance))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = "Güncellenecek en az bir alan belirtilmelidir (enabled veya adapterInstance).",
            });
        }

        var updated = 0;
        foreach (var id in request.Ids.Distinct())
        {
            var tag = await repo.GetByIdAsync(id, ct);
            if (tag is null) continue;

            if (request.Enabled is { } en) tag.Enabled = en;
            if (!string.IsNullOrWhiteSpace(request.AdapterInstance)) tag.AdapterInstance = request.AdapterInstance.Trim();
            tag.UpdatedAt = DateTimeOffset.UtcNow;

            if (await repo.UpdateAsync(tag, ct)) updated++;
        }

        // Etkin durum / adaptör değişimi bağlamayı etkiler → eşlemeleri tek seferde tazele.
        await synchronizer.SynchronizeAsync(ct);
        return Results.Ok(new BulkUpdateResponse { Updated = updated, Requested = request.Ids.Count });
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

    private static async Task<IResult> PreviewLegacyJsonImport(ImportTagsRequest request, EdgeGateway.Host.Tags.TagEngineeringService engineering, CancellationToken ct)
        => Results.Ok(await engineering.PlanAsync(request.Tags, "JSON import", ct));

    private static async Task<IResult> PreviewLegacyCsvImport(HttpRequest request, EdgeGateway.Host.Tags.TagEngineeringService engineering, CancellationToken ct)
    { var form=await request.ReadFormAsync(ct);var file=form.Files.FirstOrDefault();if(file is null)return Results.BadRequest("CSV file is required");try{await using var stream=await EdgeGateway.Host.Tags.BoundedUpload.ReadAsync(file.OpenReadStream(),file.Length,EdgeGateway.Host.Tags.TagEngineeringService.MaxFileBytes,ct);return Results.Ok(await engineering.PlanAsync(await engineering.ParseCsvAsync(stream,ct),"CSV import",ct));}catch(EdgeGateway.Host.Tags.UploadTooLargeException){return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);} }

    private static async Task<IResult> PreviewLegacyXlsxImport(HttpRequest request, EdgeGateway.Host.Tags.TagEngineeringService engineering, CancellationToken ct)
    { var form=await request.ReadFormAsync(ct);var file=form.Files.FirstOrDefault();if(file is null)return Results.BadRequest("XLSX file is required");try{await using var stream=await EdgeGateway.Host.Tags.BoundedUpload.ReadAsync(file.OpenReadStream(),file.Length,EdgeGateway.Host.Tags.TagEngineeringService.MaxFileBytes,ct);return Results.Ok(await engineering.PlanAsync(await engineering.ParseXlsxAsync(stream,ct),"XLSX import",ct));}catch(EdgeGateway.Host.Tags.UploadTooLargeException){return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);} }

    // ---------------------------------------------------------- Excel

    private static async Task<IResult> ExportTagsToExcel(
        ExcelService excelService,
        CancellationToken ct)
    {
        var bytes = await excelService.ExportToExcelAsync(ct);
        return Results.File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"tags_{DateTime.UtcNow:yyyyMMdd_HHmmss}.xlsx");
    }

    private static IResult GetExcelTemplate(ExcelService excelService)
    {
        var bytes = excelService.CreateTemplate();
        return Results.File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "tag_template.xlsx");
    }

    private static async Task<IResult> ImportTagsFromExcel(
        ExcelService excelService,
        AdapterTagSynchronizer synchronizer,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        HttpRequest httpRequest,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (!httpRequest.HasFormContentType || httpRequest.Form.Files.Count == 0)
        {
            return Results.BadRequest("Excel dosyası (multipart/form-data) gereklidir.");
        }

        var file = httpRequest.Form.Files[0];
        if (!Path.GetExtension(file.FileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest("Yalnızca .xlsx dosyaları kabul edilir.");
        }

        (int Imported, int Updated, int Errors) result;
        await using (var stream = await EdgeGateway.Host.Tags.BoundedUpload.ReadAsync(
            file.OpenReadStream(), file.Length, EdgeGateway.Host.Tags.TagEngineeringService.MaxFileBytes, ct))
        {
            result = await excelService.ImportFromExcelAsync(stream, ct);
        }

        // İçe aktarım sonrası adaptör aboneliklerini yenile.
        try
        {
            await synchronizer.SynchronizeAsync(ct);
            await calculated.ReloadAsync(ct);
        }
        catch (Exception ex)
        {
            var logger = loggerFactory.CreateLogger("EdgeGateway.Api.Excel");
            logger.LogError(ex, "Excel içe aktarımı sonrası adaptör senkronizasyonu başarısız.");
        }

        return Results.Ok(new ExcelImportResponse
        {
            Imported = result.Imported,
            Updated = result.Updated,
            Errors = result.Errors
        });
    }

    // ------------------------------------------------------------ CSV import/export

    private static async Task<IResult> ExportTagsToCsv(
        CsvService csvService,
        CancellationToken ct)
    {
        var bytes = await csvService.ExportToCsvAsync(ct);
        return Results.File(bytes, "text/csv; charset=utf-8", "tags.csv");
    }

    private static IResult GetCsvTemplate(
        CsvService csvService)
    {
        var bytes = csvService.CreateTemplate();
        return Results.File(bytes, "text/csv; charset=utf-8", "tag_template.csv");
    }

    private static async Task<IResult> ImportTagsFromCsv(
        CsvService csvService,
        AdapterTagSynchronizer synchronizer,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        HttpContext httpContext,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var file = httpContext.Request.Form.Files.GetFile("file");
        if (file is null || file.Length == 0)
        {
            return Results.BadRequest("'file' alanında bir CSV dosyası zorunludur.");
        }

        using var stream = file.OpenReadStream();
        var (imported, updated, errors, errorMessages) = await csvService.ImportFromCsvAsync(stream, ct);

        try
        {
            await synchronizer.SynchronizeAsync(ct);
            await calculated.ReloadAsync(ct);
        }
        catch (Exception ex)
        {
            var logger = loggerFactory.CreateLogger("EdgeGateway.Api.Csv");
            logger.LogError(ex, "CSV içe aktarımı sonrası adaptör senkronizasyonu başarısız.");
        }

        return Results.Ok(new CsvImportResponse
        {
            Imported = imported,
            Updated = updated,
            Errors = errors,
            ErrorMessages = errorMessages
        });
    }

    private static async Task<IResult> ExportRawHistoryCsv(
        EdgeGateway.Host.Scada.HistoryQueryService historyService,
        HttpContext httpContext,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var tagIds = httpContext.Request.Query["tagIds"].ToString();
        var fromParam = httpContext.Request.Query["from"].ToString();
        var toParam = httpContext.Request.Query["to"].ToString();

        if (string.IsNullOrWhiteSpace(tagIds))
        {
            return Results.BadRequest("tagIds query parameter is required (comma-separated).");
        }

        var tags = tagIds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (tags.Length == 0)
        {
            return Results.BadRequest("At least one tagId is required.");
        }
        if (tags.Length > EdgeGateway.Host.Scada.HistoryQueryService.MaxExportTags)
        {
            return Results.BadRequest(
                $"At most {EdgeGateway.Host.Scada.HistoryQueryService.MaxExportTags} distinct tagIds may be exported at once.");
        }
        if (tags.Any(tag => tag.Length > EdgeGateway.Host.Scada.HistoryQueryService.MaxExportTagIdLength))
        {
            return Results.BadRequest(
                $"Each tagId must be at most {EdgeGateway.Host.Scada.HistoryQueryService.MaxExportTagIdLength} characters.");
        }

        var now = DateTimeOffset.UtcNow;
        if (!TryParseExportTime(toParam, now, out var to)
            || !TryParseExportTime(fromParam, to.AddHours(-1), out var from))
        {
            return Results.BadRequest("from and to must be valid ISO-8601 timestamps.");
        }
        from = from.ToUniversalTime();
        to = to.ToUniversalTime();
        if (from >= to)
        {
            return Results.BadRequest("from must be earlier than to.");
        }
        if (to - from > EdgeGateway.Host.Scada.HistoryQueryService.MaxExportWindow)
        {
            return Results.BadRequest(
                $"The export window may not exceed {EdgeGateway.Host.Scada.HistoryQueryService.MaxExportWindow.TotalDays:0} days.");
        }

        var rowCount = await historyService.CountRawHistoryRowsAsync(tags, from, to, ct);
        if (rowCount > EdgeGateway.Host.Scada.HistoryQueryService.MaxExportRows)
        {
            return Results.Problem(
                detail: $"The requested export exceeds the {EdgeGateway.Host.Scada.HistoryQueryService.MaxExportRows:N0}-row limit. Narrow the time range or tag selection.",
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Historian export is too large");
        }

        var logger = loggerFactory.CreateLogger("EdgeGateway.Api.CsvHistory");
        logger.LogInformation(
            "Raw history CSV export authorized: tagCount={TagCount}, rowCount={RowCount}, from={From}, to={To}",
            tags.Length, rowCount, from, to);

        var fileName = $"history_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.csv";
        return Results.Stream(
            stream => historyService.WriteRawHistoryCsvAsync(stream, tags, from, to, ct),
            "text/csv; charset=utf-8",
            fileName);

        static bool TryParseExportTime(
            string value,
            DateTimeOffset fallback,
            out DateTimeOffset parsed)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                parsed = fallback;
                return true;
            }

            return DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out parsed);
        }
    }

    // ------------------------------------------------------------ Discovery

    private static async Task<IResult> DiscoverTags(
        IDiscoveryScanner scanner,
        DiscoveryRequest request,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.AdapterInstanceId))
        {
            return Results.BadRequest(new ErrorResponse { Error = "AdapterInstanceId is required." });
        }

        var logger = loggerFactory.CreateLogger("EdgeGateway.Api.Discovery");
        logger.LogInformation(
            "Tag discovery requested: adapterType={AdapterType}, connectionString={ConnectionString}",
            "configured",
            "(redacted)");

        IReadOnlyList<TagDefinition> tags;
        try { tags = await scanner.DiscoverAsync(request.AdapterInstanceId, ct); }
        catch (KeyNotFoundException e) { return Results.NotFound(new ErrorResponse { Error = e.Message }); }

        logger.LogInformation(
            "Tag discovery completed: {TagCount} tags found, errors={ErrorCount}",
            tags.Count,
            scanner.CurrentProgress.Errors);

        return Results.Ok(new DiscoveryResponse
        {
            Tags = tags.ToList(),
            Progress = scanner.CurrentProgress
        });
    }

    private static IResult DiscoveryProgress(IDiscoveryScanner scanner)
    {
        return Results.Ok(scanner.CurrentProgress);
    }

    private static async Task<IResult> ImportDiscoveredTags(
        EdgeGateway.Host.Tags.TagEngineeringService engineering,
        IAdapterInstanceRepository instances,
        AdapterTagSynchronizer synchronizer,
        EdgeGateway.Host.Scada.CalculatedTagEvaluator calculated,
        ImportTagsRequest request,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (request.Tags.Count == 0)
        {
            return Results.BadRequest("En az bir etiket gönderilmelidir.");
        }

        if (string.IsNullOrWhiteSpace(request.AdapterInstanceId))
            return Results.BadRequest(new ErrorResponse { Error = "AdapterInstanceId is required." });
        var instance = await instances.GetByIdAsync(request.AdapterInstanceId, ct);
        if (instance is null)
            return Results.NotFound(new ErrorResponse { Error = $"Connection '{request.AdapterInstanceId}' does not exist." });
        if (request.Tags.Any(t => !string.Equals(t.AdapterInstance, instance.Id, StringComparison.OrdinalIgnoreCase)))
            return Results.BadRequest(new ErrorResponse { Error = "Every discovered tag must retain the selected Connection identity." });

        var logger = loggerFactory.CreateLogger("EdgeGateway.Api.Discovery");
        var plan = await engineering.PlanAsync(request.Tags, $"Discovery via {instance.Id}", ct);
        if (!plan.CanApply)
            return Results.UnprocessableEntity(new DiscoveryImportError { Error = "Discovered tags failed canonical validation.", Plan = plan });
        var count = await engineering.ApplyAsync(plan, "discovery", "Reviewed discovery import", ct);

        // İçe aktarılan etiketleri ANINDA canlı adaptörlere bağla; böylece
        // yeniden başlatmadan abonelik kurulur ve telemetri akmaya başlar.
        var subscribed = 0;
        try
        {
            subscribed = await synchronizer.SynchronizeAsync(ct);
            await calculated.ReloadAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "İçe aktarım sonrası adaptör senkronizasyonu başarısız.");
            return Results.Json(new ImportResultResponse
            {
                Imported = count,
                Subscribed = 0,
                Error = "Tags were applied, but subscription synchronization failed.",
                Stage = "subscription"
            }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        logger.LogInformation(
            "Etiket içe aktarımı: {Imported} kaydedildi, {Subscribed} etiket adaptörlere abone edildi.",
            count, subscribed);

        return Results.Ok(new ImportResultResponse { Imported = count, Subscribed = subscribed });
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
        ProtocolAdapterRegistry registry,
        RuntimeConfig config,
        SystemDiagnosticsSampler diagnostics,
        HubConnectionCounter connections,
        CancellationToken ct)
    {
        var status = await monitoring.GetGatewayStatusAsync(ct);
        status.PendingChannelItems = worker.PendingCount;
        status.ChannelCapacity = worker.Capacity;
        status.DiskUsagePercent = await diskMonitor.GetUsagePercentageAsync(config.PurgeDiskPath, ct);
        status.LastPurgeRun = purge.LastRunAt;
        status.LastPurgeDeletedRows = purge.LastDeletedRows;
        status.LastPurgeRule = purge.LastRule;

        status.Uptime = GatewayRuntime.Uptime.ToString(@"dd\.hh\:mm\:ss");
        status.IngestRate = worker.IngestRatePerSecond;

        // Süreç sağlığı (CPU/RAM/thread + canlı istemci sayısı).
        var diag = diagnostics.Sample();
        status.CpuUsagePercent = diag.CpuUsagePercent;
        status.WorkingSetBytes = diag.WorkingSetBytes;
        status.ManagedMemoryBytes = diag.ManagedMemoryBytes;
        status.ThreadCount = diag.ThreadCount;
        status.Gen2Collections = diag.Gen2Collections;
        status.ActiveConnections = connections.Current;

        // Canlı adaptör sağlığı — yönetim panosundaki "Adapter Health" tablosu.
        status.AdapterHealths = registry.GetAll()
            .Select(entry => new AdapterStatus
            {
                InstanceName = entry.Configuration.InstanceName,
                AdapterType = entry.Adapter.AdapterType,
                Health = entry.Adapter.Health.ToString(),
                LastSuccessfulRead = entry.Adapter.LastSuccessfulRead,
                SuccessfulReadCount = entry.Adapter.SuccessfulReadCount,
                FailedReadCount = entry.Adapter.FailedReadCount,
                SubscribedTags = entry.Configuration.Tags?.Count ?? 0
            })
            .OrderBy(a => a.InstanceName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Results.Ok(status);
    }

    // ---------------------------------------------------------------- Alarms

    private static async Task<IResult> GetAllAlarmRules(IAlarmEngine engine, CancellationToken ct)
    {
        var rules = await engine.GetAllRulesAsync(ct);
        return Results.Ok(rules.ToList());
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

    private static async Task<IResult> GetActiveAlarms(IScadaAlarmRepository repository, CancellationToken ct)
    {
        var alarms = await repository.GetActiveEventsAsync(ct);
        return Results.Ok(alarms.ToList());
    }

    private static async Task<IResult> GetAlarmHistory(IAlarmEngine engine, int? limit, CancellationToken ct)
    {
        var alarms = await engine.GetAlarmHistoryAsync(limit ?? 100, ct);
        return Results.Ok(alarms.ToList());
    }

    private static async Task<IResult> GetAlarmById(IAlarmEngine engine, long id, CancellationToken ct)
    {
        var alarm = await engine.GetAlarmByIdAsync(id, ct);
        return alarm is null ? Results.NotFound() : Results.Ok(alarm);
    }

    private static async Task<IResult> AcknowledgeAlarm(
        HttpContext context,
        IAlarmEngine engine,
        long id,
        AcknowledgeRequest? request,
        CancellationToken ct)
    {
        _ = request; // Compatibility body field is intentionally not trusted for audit identity.
        var ok = await engine.AcknowledgeAlarmAsync(id, JwtIdentity.ResolveUser(context.User), ct);
        return ok ? Results.Ok() : Results.NotFound();
    }

    /// <summary>Birden fazla alarmı tek istekte onaylar (alarm merkezi toplu işlem).</summary>
    private static async Task<IResult> AcknowledgeAlarms(
        HttpContext context,
        IAlarmEngine engine,
        BulkAcknowledgeRequest request,
        CancellationToken ct)
    {
        if (request.AlarmIds.Count == 0)
        {
            return Results.BadRequest("En az bir alarm kimliği gönderilmelidir.");
        }

        var acknowledged = 0;
        var actor = JwtIdentity.ResolveUser(context.User);
        foreach (var id in request.AlarmIds)
        {
            if (await engine.AcknowledgeAlarmAsync(id, actor, ct))
            {
                acknowledged++;
            }
        }

        // Onay sonrası güncel aktif alarm listesini döndür (UI doğrudan kullanır).
        var active = await engine.GetActiveAlarmsAsync(ct);
        return Results.Ok(active.ToList());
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

    private static IResult GetConfig(RuntimeConfig config) => Results.Ok(ToSafeConfig(config));

    private static IResult UpdateConfig(
        RuntimeConfig config, ITagFilter tagFilter, [FromBody] RuntimeConfig incoming)
    {
        if (!TryCreateRuntimeConfigUpdate(config, incoming, out var candidate, out var error))
        {
            return Results.BadRequest(new ErrorResponse { Error = error! });
        }

        // Persist the validated detached candidate first. A failed write must not
        // partially mutate either the live config singleton or the live filter.
        RuntimeConfigStore.Save(candidate);
        RuntimeConfigStore.CopyFrom(config, candidate);
        if (tagFilter is DeadbandFilter deadbandFilter)
            deadbandFilter.Deadband = candidate.Deadband;

        return Results.Ok(ToSafeConfig(config));
    }

    internal static bool TryCreateRuntimeConfigUpdate(
        RuntimeConfig current,
        RuntimeConfig incoming,
        out RuntimeConfig candidate,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(incoming);

        candidate = RuntimeConfigStore.Clone(current);
        candidate.Deadband = incoming.Deadband;
        candidate.MqttHost = incoming.MqttHost;
        candidate.MqttPort = incoming.MqttPort;
        candidate.MqttTopic = incoming.MqttTopic;
        candidate.MqttClientId = incoming.MqttClientId ?? string.Empty;
        candidate.MqttUsername = incoming.MqttUsername ?? string.Empty;
        // An empty password means "keep the stored secret". GET responses never
        // expose it, so a read-modify-write UI would otherwise erase the credential.
        if (!string.IsNullOrEmpty(incoming.MqttPassword))
            candidate.MqttPassword = incoming.MqttPassword;
        candidate.MqttUseTls = incoming.MqttUseTls;
        candidate.MqttCaCertificatePath = incoming.MqttCaCertificatePath ?? string.Empty;
        candidate.MqttClientCertificatePath = incoming.MqttClientCertificatePath ?? string.Empty;
        if (!string.IsNullOrEmpty(incoming.MqttClientCertificatePassword))
            candidate.MqttClientCertificatePassword = incoming.MqttClientCertificatePassword;
        candidate.MqttTlsTargetHost = incoming.MqttTlsTargetHost ?? string.Empty;
        candidate.MqttCheckCertificateRevocation = incoming.MqttCheckCertificateRevocation;

        candidate.ModbusHost = incoming.ModbusHost;
        candidate.ModbusPort = incoming.ModbusPort;
        candidate.ModbusUnitId = incoming.ModbusUnitId;
        candidate.ModbusPollIntervalMs = incoming.ModbusPollIntervalMs;
        candidate.ModbusEnabled = incoming.ModbusEnabled;
        candidate.OpcUaEndpoint = incoming.OpcUaEndpoint;
        candidate.OpcUaSecurityPolicy = incoming.OpcUaSecurityPolicy;
        candidate.OpcUaAuthMode = incoming.OpcUaAuthMode;
        candidate.PurgeCheckInterval = incoming.PurgeCheckInterval;
        candidate.PurgeDiskPath = incoming.PurgeDiskPath;
        candidate.PurgeMaxAgeDays = incoming.PurgeMaxAgeDays;
        candidate.EnableWorkOrderApproval = incoming.EnableWorkOrderApproval;
        candidate.ApprovalStructure = incoming.ApprovalStructure;
        candidate.ApprovalRoles = incoming.ApprovalRoles;

        error = RuntimeConfigValidator.GetValidationError(candidate);
        return error is null;
    }

    /// <summary>
    /// Returns a detached configuration view with write-only credentials removed.
    /// The concrete type is retained so source-generated JSON metadata remains valid.
    /// </summary>
    internal static RuntimeConfig ToSafeConfig(RuntimeConfig source) => new()
    {
        DemoMode = source.DemoMode,
        Deadband = source.Deadband,
        MqttHost = source.MqttHost,
        MqttPort = source.MqttPort,
        MqttTopic = source.MqttTopic,
        MqttClientId = source.MqttClientId,
        MqttUsername = source.MqttUsername,
        MqttPassword = string.Empty,
        MqttUseTls = source.MqttUseTls,
        MqttCaCertificatePath = source.MqttCaCertificatePath,
        MqttClientCertificatePath = source.MqttClientCertificatePath,
        MqttClientCertificatePassword = string.Empty,
        MqttTlsTargetHost = source.MqttTlsTargetHost,
        MqttCheckCertificateRevocation = source.MqttCheckCertificateRevocation,
        PurgeCheckInterval = source.PurgeCheckInterval,
        PurgeDiskPath = source.PurgeDiskPath,
        PurgeMaxAgeDays = source.PurgeMaxAgeDays,
        ModbusHost = source.ModbusHost,
        ModbusPort = source.ModbusPort,
        ModbusUnitId = source.ModbusUnitId,
        ModbusPollIntervalMs = source.ModbusPollIntervalMs,
        ModbusEnabled = source.ModbusEnabled,
        OpcUaEndpoint = source.OpcUaEndpoint,
        OpcUaSecurityPolicy = source.OpcUaSecurityPolicy,
        OpcUaAuthMode = source.OpcUaAuthMode,
        EnableWorkOrderApproval = source.EnableWorkOrderApproval,
        ApprovalStructure = source.ApprovalStructure,
        ApprovalRoles = source.ApprovalRoles,
    };

    internal static async Task<IResult> UpdateDemoMode(
        RuntimeConfig config, PurgeBackgroundService purge, DemoModeDto incoming, CancellationToken ct)
    {
        var candidate = RuntimeConfigStore.Clone(config);
        candidate.DemoMode = incoming.Enabled;
        // A failed write must not enable deletion or change the displayed state.
        RuntimeConfigStore.Save(candidate);
        config.DemoMode = candidate.DemoMode;
        await purge.NotifyDemoModeChangedAsync(ct);
        return Results.Ok(new DemoModeDto { Enabled = config.DemoMode });
    }

    /// <summary>Veri saklama (purge) ayarlarını döndürür.</summary>
    private static IResult GetPurgeConfig(RuntimeConfig config) => Results.Ok(new PurgeConfigDto
    {
        CheckInterval = config.PurgeCheckInterval,
        DiskPath = config.PurgeDiskPath,
        MaxAgeDays = config.PurgeMaxAgeDays
    });

    /// <summary>Veri saklama (purge) ayarlarını günceller ve diske kalıcı yazar.</summary>
    private static IResult UpdatePurgeConfig(RuntimeConfig config, PurgeConfigDto incoming)
    {
        if (!TimeSpan.TryParse(incoming.CheckInterval, CultureInfo.InvariantCulture, out _))
        {
            return Results.BadRequest("CheckInterval 'hh:mm:ss' biçiminde olmalıdır.");
        }

        if (incoming.MaxAgeDays <= 0)
        {
            return Results.BadRequest("MaxAgeDays 0'dan büyük olmalıdır.");
        }

        config.PurgeCheckInterval = incoming.CheckInterval;
        config.PurgeMaxAgeDays = incoming.MaxAgeDays;
        if (!string.IsNullOrWhiteSpace(incoming.DiskPath))
        {
            config.PurgeDiskPath = incoming.DiskPath;
        }

        RuntimeConfigStore.Save(config);
        return Results.Ok(new PurgeConfigDto
        {
            CheckInterval = config.PurgeCheckInterval,
            DiskPath = config.PurgeDiskPath,
            MaxAgeDays = config.PurgeMaxAgeDays
        });
    }

    /// <summary>Global deadband eşiğini canlı olarak günceller.</summary>
    private static IResult UpdateDeadband(RuntimeConfig config, ITagFilter tagFilter, DeadbandDto incoming)
    {
        if (incoming.Deadband < 0)
        {
            return Results.BadRequest("Deadband negatif olamaz.");
        }

        if (tagFilter is DeadbandFilter deadbandFilter)
        {
            deadbandFilter.Deadband = incoming.Deadband;
        }

        config.Deadband = incoming.Deadband;
        RuntimeConfigStore.Save(config);
        return Results.Ok(new DeadbandDto { Deadband = config.Deadband });
    }

    /// <summary>Veri saklama süresi ve izlenen disk yolunu günceller.</summary>
    private static IResult UpdateRetention(RuntimeConfig config, RetentionDto incoming)
    {
        if (incoming.RetentionDays <= 0)
        {
            return Results.BadRequest("RetentionDays 0'dan büyük olmalıdır.");
        }

        config.PurgeMaxAgeDays = incoming.RetentionDays;
        if (!string.IsNullOrWhiteSpace(incoming.DiskPath))
        {
            config.PurgeDiskPath = incoming.DiskPath;
        }

        RuntimeConfigStore.Save(config);
        return Results.Ok(new RetentionDto
        {
            RetentionDays = config.PurgeMaxAgeDays,
            DiskPath = config.PurgeDiskPath
        });
    }

    // --------------------------------------------------------------- Auth

    public static async Task<IResult> Login(
        IConfiguration configuration,
        IUserRepository users,
        LoginRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Username and password are required." });
        }
        if (request.Password.Length > EdgeGateway.Core.Security.PasswordPolicy.MaximumLength)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Password is too long." });
        }

        static string Or(string? value, string fallback)
            => string.IsNullOrWhiteSpace(value) ? fallback : value;

        var jwtSection = configuration.GetSection("Jwt");
        var secret = jwtSection["Secret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return Results.Problem(
                detail: "JWT signing is not configured.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        var issuer = Or(jwtSection["Issuer"], "EdgeGateway");
        var audience = Or(jwtSection["Audience"], "EdgeGatewayApi");

        // Configured credentials are consumed only by Program's one-time database
        // seed. Authentication itself is exclusively against the managed, hashed
        // user record so deleting an account cannot resurrect a config identity.
        var dbUser = await users.GetByUsernameAsync(request.Username, ct);
        if (dbUser is null)
        {
            return Results.Unauthorized();
        }
        if (!dbUser.Enabled)
        {
            return Results.Json(
                new ErrorResponse { Error = "Hesap devre dışı bırakılmış." }, statusCode: 403);
        }
        if (!EdgeGateway.Core.Security.PasswordHasher.Verify(request.Password, dbUser.PasswordHash))
        {
            return Results.Unauthorized();
        }

        var authenticatedRole = dbUser.Role;
        var authenticatedDisplayName =
            string.IsNullOrWhiteSpace(dbUser.FullName) ? dbUser.Username : dbUser.FullName;

        // Fail closed if persistent identity data is invalid. Silently coercing an
        // unknown role to Viewer would still grant access to process data.
        if (!RbacRoles.All.Contains(authenticatedRole))
        {
            return Results.Json(
                new ErrorResponse { Error = "Hesap rolü geçersiz; yönetici müdahalesi gereklidir." },
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (EdgeGateway.Core.Security.PasswordHasher.NeedsRehash(dbUser.PasswordHash))
        {
            await users.SetPasswordHashAsync(
                dbUser.Id,
                EdgeGateway.Core.Security.PasswordHasher.Hash(request.Password),
                ct);
        }

        // --- Build JWT with the user's actual role ---
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret));
        var signingCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, request.Username),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("uid", dbUser.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim("sv", dbUser.SecurityVersion.ToString(CultureInfo.InvariantCulture)),
            new Claim("role", authenticatedRole)
        };

        if (!string.IsNullOrWhiteSpace(authenticatedDisplayName))
        {
            claims.Add(new Claim("display_name", authenticatedDisplayName));
        }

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

        await users.TouchLastLoginAsync(dbUser.Id, DateTimeOffset.UtcNow, ct);

        return Results.Ok(new LoginResponse
        {
            Token = tokenString,
            ExpiresAt = DateTime.UtcNow.AddHours(8),
            TokenType = "Bearer",
            Role = authenticatedRole,
            DisplayName = authenticatedDisplayName
        });
    }

    // ------------------------------------------------ Private Dashboard

    private static async Task<IResult> GetDashboardSummary(
        IMonitoringService monitoring,
        IScadaAlarmRepository alarmRepository,
        IngestionWorker worker,
        CancellationToken ct)
    {
        var status = await monitoring.GetGatewayStatusAsync(ct);
        var alarmSummary = await alarmRepository.GetSummaryAsync(ct);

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

    private static async Task<IResult> GetAlarmSummaryEndpoint(IScadaAlarmRepository alarmRepository, CancellationToken ct)
    {
        var summary = await alarmRepository.GetSummaryAsync(ct);
        return Results.Ok(summary);
    }

    // --------------------------------------------------------------- Health

    private static IResult Health() => Results.Ok(new HealthResponse
    {
        Status = "Healthy",
        Timestamp = DateTime.UtcNow
    });

    private static async Task<IResult> Ready(
        ISqliteConnectionFactory db,
        IDiskMonitor disk,
        RuntimeConfig config,
        IGatewayLeadership leadership,
        CancellationToken ct)
    {
        try
        {
            if (!leadership.IsReady || !leadership.IsLeader)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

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

            return Results.Ok(new HealthResponse { Status = "Ready", Timestamp = DateTime.UtcNow });
        }
        catch
        {
            return Results.StatusCode(503);
        }
    }
}

// ----------------------------------------------------------- Request / Response DTOs

/// <summary>Excel içe aktarım yanıtı.</summary>
public sealed class CsvImportResponse
{
    public int Imported { get; set; }
    public int Updated { get; set; }
    public int Errors { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public sealed class ExcelImportResponse
{
    public int Imported { get; set; }
    public int Updated { get; set; }
    public int Errors { get; set; }
}

public sealed class ImportTagsRequest
{
    public List<TagDefinition> Tags { get; set; } = new();
    public string? AdapterInstanceId { get; set; }
}

public sealed class DiscoveryImportError
{
    public string Error { get; set; } = string.Empty;
    public TagChangePlan Plan { get; set; } = new();
}

/// <summary>Toplu etiket silme isteği — silinecek veritabanı satır kimlikleri.</summary>
public sealed class BulkDeleteTagsRequest
{
    public List<long> Ids { get; set; } = new();
}

/// <summary>
/// Toplu etiket güncelleme isteği — seçili etiketlere ortak alan değişikliği.
/// Yalnızca null olmayan alanlar uygulanır.
/// </summary>
public sealed class BulkUpdateTagsRequest
{
    public List<long> Ids { get; set; } = new();

    /// <summary>Verilirse tüm seçili etiketlerin etkin durumu bu değere ayarlanır.</summary>
    public bool? Enabled { get; set; }

    /// <summary>Verilirse tüm seçili etiketler bu adaptör/cihaza yeniden atanır.</summary>
    public string? AdapterInstance { get; set; }
}

/// <summary>Toplu güncelleme sonucu.</summary>
public sealed class BulkUpdateResponse
{
    public int Updated { get; set; }
    public int Requested { get; set; }
}

/// <summary>Toplu silme sonucu.</summary>
public sealed class BulkDeleteResponse
{
    /// <summary>Gerçekten silinen satır sayısı.</summary>
    public int Deleted { get; set; }

    /// <summary>İstemcinin silinmesini istediği toplam kimlik sayısı.</summary>
    public int Requested { get; set; }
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
    public string AdapterInstanceId { get; set; } = string.Empty;
}

public sealed class DiscoveryResponse
{
    // NOT: Native AOT altında source-generated JSON bağlamı somut tip ister;
    // IReadOnlyList<T> serileştirilemez.
    public List<TagDefinition> Tags { get; set; } = new();
    public DiscoveryProgress Progress { get; set; } = new();
}

/// <summary>Keşif içe aktarım sonucu.</summary>
public sealed class ImportResultResponse
{
    /// <summary>Veritabanına yazılan (eklenen veya güncellenen) etiket sayısı.</summary>
    public int Imported { get; set; }

    /// <summary>İçe aktarım sonrası adaptörlere abone edilen toplam etiket sayısı.</summary>
    public int Subscribed { get; set; }
    public string? Error { get; set; }
    public string? Stage { get; set; }
}

/// <summary>Toplu alarm onaylama isteği.</summary>
public sealed class BulkAcknowledgeRequest
{
    public List<long> AlarmIds { get; set; } = new();
    public string? AcknowledgedBy { get; set; }
}

/// <summary>Persisted 48-hour demo history preference.</summary>
public sealed class DemoModeDto
{
    public bool Enabled { get; set; }
}

/// <summary>Veri saklama (purge) ayarları kablo formatı.</summary>
public sealed class PurgeConfigDto
{
    public string CheckInterval { get; set; } = "00:10:00";
    public string DiskPath { get; set; } = "/data";
    public int MaxAgeDays { get; set; } = 30;
}

/// <summary>Global deadband eşiği kablo formatı.</summary>
public sealed class DeadbandDto
{
    public double Deadband { get; set; }
}

/// <summary>Veri saklama süresi kablo formatı.</summary>
public sealed class RetentionDto
{
    public int RetentionDays { get; set; } = 30;
    public string DiskPath { get; set; } = "/data";
}

/// <summary>JWT oturum açma yanıtı.</summary>
public sealed class LoginResponse
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public string TokenType { get; set; } = "Bearer";
    public string? Role { get; set; }
    public string? DisplayName { get; set; }
}

/// <summary>Sağlık / hazırlık probu yanıtı.</summary>
public sealed class HealthResponse
{
    public string Status { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
}

/// <summary>Genel hata yanıtı (anonim tip yerine — AOT güvenli).</summary>
public sealed class ErrorResponse
{
    public string Error { get; set; } = string.Empty;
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
