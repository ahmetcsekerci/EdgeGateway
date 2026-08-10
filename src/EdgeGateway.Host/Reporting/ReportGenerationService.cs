using System.Diagnostics;
using System.Net;
using EdgeGateway.Host.Scada;

namespace EdgeGateway.Host.Reporting;

/// <summary>
/// Orchestrates durable logging, data collection, artifact generation, atomic moves,
/// and optional email delivery. Artifact generation is all-or-nothing.
/// </summary>
public sealed class ReportGenerationService
{
    private readonly ReportingRepository _repository;
    private readonly ReportDataService _dataService;
    private readonly ReportArtifactStore _artifactStore;
    private readonly ReportArtifactRenderer _renderer;
    private readonly SmtpNotificationService _smtp;
    private readonly IReportExecutionGate _executionGate;
    private readonly ReportingOptions _options;
    private readonly ILogger<ReportGenerationService> _logger;
    private readonly SemaphoreSlim _generationSlots;

    public ReportGenerationService(
        ReportingRepository repository,
        ReportDataService dataService,
        ReportArtifactStore artifactStore,
        ReportArtifactRenderer renderer,
        SmtpNotificationService smtp,
        IReportExecutionGate executionGate,
        ReportingOptions options,
        ILogger<ReportGenerationService> logger)
    {
        _repository = repository;
        _dataService = dataService;
        _artifactStore = artifactStore;
        _renderer = renderer;
        _smtp = smtp;
        _executionGate = executionGate;
        _options = options;
        _logger = logger;
        _generationSlots = new SemaphoreSlim(Math.Clamp(options.MaxConcurrentGenerations, 1, 8));
    }

    public async Task<ReportLogRecord> GenerateAsync(
        ReportGenerationCommand generation,
        CancellationToken cancellationToken = default)
    {
        await _generationSlots.WaitAsync(cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        var targets = new List<ReportArtifactTarget>();
        ReportLogRecord? log = null;

        try
        {
            await EnsureExecutionOwnershipAsync(cancellationToken);
            var started = DateTimeOffset.UtcNow;
            log = await _repository.BeginLogAsync(generation, started, cancellationToken);
            var data = await _dataService.CollectAsync(
                generation.ReportType,
                generation.WindowHours,
                cancellationToken);

            foreach (var format in generation.Formats)
            {
                var target = _artifactStore.CreateTarget(
                    generation.ReportType,
                    log.Id,
                    format,
                    data.GeneratedAtUtc);
                targets.Add(target);
                await _renderer.RenderAsync(format, data, target.TemporaryPath, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            await EnsureExecutionOwnershipAsync(cancellationToken);
            foreach (var target in targets)
            {
                _artifactStore.Commit(target);
            }
            cancellationToken.ThrowIfCancellationRequested();

            bool? emailSuccess = null;
            string? emailMessage = "No recipients requested; artifacts are available for download.";
            if (generation.Recipients.Count > 0)
            {
                try
                {
                    await EnsureExecutionOwnershipAsync(cancellationToken);
                    var email = await _smtp.SendReportEmailAsync(
                        generation.Recipients,
                        $"{_options.EmailSubjectPrefix}: {data.Title}",
                        BuildEmailBody(data),
                        targets.Select(x => x.FinalPath).ToList(),
                        cancellationToken);
                    emailSuccess = email.Success;
                    emailMessage = email.Message;
                    cancellationToken.ThrowIfCancellationRequested();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    emailSuccess = false;
                    emailMessage = ex.Message;
                    _logger.LogWarning(ex, "Report {ReportId} email delivery failed.", log.Id);
                }
            }

            var completed = DateTimeOffset.UtcNow;
            stopwatch.Stop();
            var pdfPath = targets.FirstOrDefault(x => x.Format == ReportFormats.Pdf)?.FinalPath;
            var excelPath = targets.FirstOrDefault(x => x.Format == ReportFormats.Excel)?.FinalPath;
            await _repository.CompleteLogAsync(
                log.Id,
                ReportRunStatuses.Success,
                completed,
                stopwatch.ElapsedMilliseconds,
                pdfPath,
                excelPath,
                emailSuccess,
                emailMessage,
                errorMessage: null,
                CancellationToken.None);

            ApplyCompletion(log, ReportRunStatuses.Success, completed, stopwatch.ElapsedMilliseconds,
                pdfPath, excelPath, emailSuccess, emailMessage, errorMessage: null);
            _logger.LogInformation(
                "Report {ReportId} generated ({ReportType}, {Formats}) in {DurationMs} ms; email={EmailResult}.",
                log.Id,
                generation.ReportType,
                string.Join(',', generation.Formats),
                stopwatch.ElapsedMilliseconds,
                emailSuccess?.ToString() ?? "not requested");
            return log;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            _artifactStore.Cleanup(targets);
            if (log is null) throw;

            var completed = DateTimeOffset.UtcNow;
            await _repository.CompleteLogAsync(
                log.Id,
                ReportRunStatuses.Cancelled,
                completed,
                stopwatch.ElapsedMilliseconds,
                pdfPath: null,
                excelPath: null,
                emailSuccess: null,
                emailMessage: null,
                errorMessage: "Report generation was cancelled.",
                CancellationToken.None);
            ApplyCompletion(log, ReportRunStatuses.Cancelled, completed, stopwatch.ElapsedMilliseconds,
                null, null, null, null, "Report generation was cancelled.");
            return log;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _artifactStore.Cleanup(targets);
            if (log is null) throw;

            var completed = DateTimeOffset.UtcNow;
            var error = Truncate(ex.Message, 4000);
            await _repository.CompleteLogAsync(
                log.Id,
                ReportRunStatuses.Failed,
                completed,
                stopwatch.ElapsedMilliseconds,
                pdfPath: null,
                excelPath: null,
                emailSuccess: null,
                emailMessage: null,
                errorMessage: error,
                CancellationToken.None);
            ApplyCompletion(log, ReportRunStatuses.Failed, completed, stopwatch.ElapsedMilliseconds,
                null, null, null, null, error);
            _logger.LogError(ex, "Report {ReportId} generation failed.", log.Id);
            return log;
        }
        finally
        {
            _generationSlots.Release();
        }
    }

    private static string BuildEmailBody(ReportDataSet data)
    {
        var title = WebUtility.HtmlEncode(data.Title);
        return $"""
            <!DOCTYPE html>
            <html><body style="font-family:Segoe UI,Arial,sans-serif;background:#f8fafc;color:#0f172a;padding:24px">
              <div style="max-width:640px;margin:auto;background:white;border:1px solid #e2e8f0;border-radius:12px;padding:24px">
                <h2 style="margin-top:0">{title}</h2>
                <p>Reporting window: {data.WindowStartUtc:yyyy-MM-dd HH:mm} UTC — {data.WindowEndUtc:yyyy-MM-dd HH:mm} UTC</p>
                <table style="border-collapse:collapse;width:100%">
                  <tr><td style="padding:8px;border-bottom:1px solid #e2e8f0">OEE</td><td style="padding:8px;border-bottom:1px solid #e2e8f0"><strong>{data.Oee.OeePercent:N1}%</strong></td></tr>
                  <tr><td style="padding:8px;border-bottom:1px solid #e2e8f0">Produced parts</td><td style="padding:8px;border-bottom:1px solid #e2e8f0">{data.Production.ProducedParts:N0}</td></tr>
                  <tr><td style="padding:8px;border-bottom:1px solid #e2e8f0">Downtime</td><td style="padding:8px;border-bottom:1px solid #e2e8f0">{data.Oee.DowntimeMinutes:N1} min</td></tr>
                  <tr><td style="padding:8px">Alarm events</td><td style="padding:8px">{data.AlarmSummary.Total:N0}</td></tr>
                </table>
                <p style="color:#64748b;font-size:12px">Generated automatically by EdgeGateway. Report files are attached.</p>
              </div>
            </body></html>
            """;
    }

    private static void ApplyCompletion(
        ReportLogRecord log,
        string status,
        DateTimeOffset completed,
        long durationMs,
        string? pdfPath,
        string? excelPath,
        bool? emailSuccess,
        string? emailMessage,
        string? errorMessage)
    {
        log.Status = status;
        log.CompletedAtUtc = completed;
        log.DurationMs = durationMs;
        log.PdfPath = pdfPath;
        log.ExcelPath = excelPath;
        log.EmailSuccess = emailSuccess;
        log.EmailMessage = emailMessage;
        log.ErrorMessage = errorMessage;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private async Task EnsureExecutionOwnershipAsync(CancellationToken cancellationToken)
    {
        if (!await _executionGate.CanExecuteAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "Report generation lost HA leadership before committing its side effects.");
        }
    }
}
