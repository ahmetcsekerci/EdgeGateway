using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using EdgeGateway.Host.Api;
using System.Text.Json;

namespace EdgeGateway.Host.Reporting;

/// <summary>Scheduled and on-demand reporting REST API.</summary>
public static class ReportingEndpoints
{
    private static readonly EdgeJsonContext ReportingJsonContext = new(
        new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static void MapReportingApi(this WebApplication app)
    {
        var reports = app.MapGroup("/api/reports")
            .RequireAuthorization(RbacPolicies.RequireSupervisor);
        reports.MapGet("/schedules", GetSchedules);
        reports.MapPost("/schedules", CreateSchedule);
        reports.MapPut("/schedules/{id}", UpdateSchedule);
        reports.MapDelete("/schedules/{id}", DeleteSchedule);
        reports.MapGet("/logs", GetLogs);
        reports.MapPost("/generate", GenerateReport);
        reports.MapGet("/logs/{id}/download/{format}", DownloadReport);
    }

    private static async Task<IResult> GetSchedules(
        ReportingRepository repository,
        CancellationToken cancellationToken)
    {
        var records = await repository.ListSchedulesAsync(cancellationToken);
        return Results.Ok(records.Select(x => x.ToDto()).ToList());
    }

    private static async Task<IResult> CreateSchedule(
        ReportingRepository repository,
        IReportExecutionGate executionGate,
        ReportRequestValidator validator,
        ReportScheduleRequest request,
        CancellationToken cancellationToken)
    {
        if (!await executionGate.CanExecuteAsync(cancellationToken)) return PassiveInstance();
        var validation = validator.ValidateSchedule(request, DateTimeOffset.UtcNow);
        if (!validation.IsValid) return ValidationError(validation.Errors);

        var created = await repository.CreateScheduleAsync(validation.Value!, cancellationToken);
        return Results.Created($"/api/reports/schedules/{created.Id}", created.ToDto());
    }

    private static async Task<IResult> UpdateSchedule(
        ReportingRepository repository,
        ReportSchedulerService scheduler,
        IReportExecutionGate executionGate,
        ReportRequestValidator validator,
        string id,
        ReportScheduleRequest request,
        CancellationToken cancellationToken)
    {
        if (!await executionGate.CanExecuteAsync(cancellationToken)) return PassiveInstance();
        if (!IsValidId(id)) return ValidationError(new List<string> { "Invalid schedule id." });
        var validation = validator.ValidateSchedule(request, DateTimeOffset.UtcNow);
        if (!validation.IsValid) return ValidationError(validation.Errors);

        scheduler.CancelSchedule(id);
        var updated = await repository.UpdateScheduleAsync(id, validation.Value!, cancellationToken);
        return updated is null ? Results.NotFound() : Results.Ok(updated.ToDto());
    }

    private static async Task<IResult> DeleteSchedule(
        ReportingRepository repository,
        ReportSchedulerService scheduler,
        IReportExecutionGate executionGate,
        string id,
        CancellationToken cancellationToken)
    {
        if (!await executionGate.CanExecuteAsync(cancellationToken)) return PassiveInstance();
        if (!IsValidId(id)) return ValidationError(new List<string> { "Invalid schedule id." });
        scheduler.CancelSchedule(id);
        return await repository.DeleteScheduleAsync(id, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
    }

    private static async Task<IResult> GetLogs(
        ReportingRepository repository,
        int? limit,
        CancellationToken cancellationToken)
    {
        var effectiveLimit = limit ?? 100;
        if (effectiveLimit is < 1 or > 500)
        {
            return ValidationError(new List<string> { "limit must be between 1 and 500." });
        }

        var records = await repository.ListLogsAsync(effectiveLimit, cancellationToken);
        return Results.Ok(records.Select(x => x.ToDto()).ToList());
    }

    private static async Task<IResult> GenerateReport(
        ReportGenerationService generationService,
        IReportExecutionGate executionGate,
        ReportRequestValidator validator,
        ReportGenerateRequest request,
        CancellationToken cancellationToken)
    {
        if (!await executionGate.CanExecuteAsync(cancellationToken)) return PassiveInstance();
        var validation = validator.ValidateGenerate(request);
        if (!validation.IsValid) return ValidationError(validation.Errors);
        var definition = validation.Value!;

        var log = await generationService.GenerateAsync(new ReportGenerationCommand
        {
            ReportType = definition.ReportType,
            Formats = new List<string>(definition.Formats),
            WindowHours = definition.WindowHours,
            Recipients = new List<string>(definition.Recipients),
        }, cancellationToken);
        var dto = log.ToDto();

        return log.Status switch
        {
            ReportRunStatuses.Failed => Results.Json(
                dto,
                ReportingJsonContext.ReportLogDto,
                statusCode: StatusCodes.Status500InternalServerError),
            ReportRunStatuses.Cancelled => Results.Json(
                dto,
                ReportingJsonContext.ReportLogDto,
                statusCode: StatusCodes.Status409Conflict),
            _ => Results.Ok(dto),
        };
    }

    private static async Task<IResult> DownloadReport(
        ReportingRepository repository,
        ReportArtifactStore artifactStore,
        string id,
        string format,
        CancellationToken cancellationToken)
    {
        if (!IsValidId(id)) return ValidationError(new List<string> { "Invalid report log id." });
        if (!ReportFormats.TryNormalize(format, out var normalizedFormat))
        {
            return ValidationError(new List<string> { "format must be Pdf or Excel." });
        }

        var log = await repository.GetLogAsync(id, cancellationToken);
        if (log is null) return Results.NotFound();

        var storedPath = normalizedFormat == ReportFormats.Pdf ? log.PdfPath : log.ExcelPath;
        if (string.IsNullOrWhiteSpace(storedPath)) return Results.NotFound();
        if (!artifactStore.TryResolveStoredPath(storedPath, out var fullPath))
        {
            return Results.Json(
                new ReportValidationErrorResponse
                {
                    Error = "Stored artifact path is outside the configured reports directory.",
                },
                ReportingJsonContext.ReportValidationErrorResponse,
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!Path.GetExtension(fullPath).Equals(
                ReportFormats.GetExtension(normalizedFormat),
                StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
        {
            return Results.NotFound();
        }

        return Results.File(
            fullPath,
            ReportFormats.GetContentType(normalizedFormat),
            Path.GetFileName(fullPath),
            enableRangeProcessing: true);
    }

    private static IResult ValidationError(List<string> errors) =>
        Results.BadRequest(new ReportValidationErrorResponse
        {
            Error = "Report request validation failed.",
            Details = errors,
        });

    private static IResult PassiveInstance() =>
        Results.Json(
            new ReportValidationErrorResponse
            {
                Error = "This gateway instance is passive; submit the request to the active instance.",
            },
            ReportingJsonContext.ReportValidationErrorResponse,
            statusCode: StatusCodes.Status409Conflict);

    private static bool IsValidId(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 64 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
