using System.Net.Mail;
using Cronos;

namespace EdgeGateway.Host.Reporting;

/// <summary>Central validation/normalization for API and scheduler inputs.</summary>
public sealed class ReportRequestValidator
{
    private const double MinWindowHours = 0.25;
    private readonly ReportingOptions _options;

    public ReportRequestValidator(ReportingOptions options) => _options = options;

    public ReportValidationResult ValidateGenerate(ReportGenerateRequest? request)
    {
        if (request is null)
        {
            return Invalid("Request body is required.");
        }

        var result = ValidateCommon(request.ReportType, request.Formats, request.WindowHours, request.Recipients);
        if (result.Value is not null)
        {
            result.Value.Name = ReportTypes.GetTitle(result.Value.ReportType);
            result.Value.Enabled = true;
        }

        return result;
    }

    public ReportValidationResult ValidateSchedule(ReportScheduleRequest? request, DateTimeOffset nowUtc)
    {
        if (request is null)
        {
            return Invalid("Request body is required.");
        }

        var result = ValidateCommon(request.ReportType, request.Formats, request.WindowHours, request.Recipients);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            result.Errors.Add("Schedule name is required.");
        }
        else if (request.Name.Trim().Length > 120)
        {
            result.Errors.Add("Schedule name must be 120 characters or fewer.");
        }

        if (!TryGetNextOccurrence(
                request.CronExpression,
                request.TimeZoneId,
                nowUtc,
                out var normalizedCron,
                out var normalizedTimeZone,
                out var nextRun,
                out var scheduleError))
        {
            result.Errors.Add(scheduleError!);
        }

        if (result.Errors.Count > 0 || result.Value is null)
        {
            result.Value = null;
            return result;
        }

        result.Value.Name = request.Name.Trim();
        result.Value.CronExpression = normalizedCron;
        result.Value.TimeZoneId = normalizedTimeZone;
        result.Value.Enabled = request.Enabled;
        result.Value.NextRunAtUtc = request.Enabled ? nextRun : null;
        return result;
    }

    public static bool TryGetNextOccurrence(
        string? cron,
        string? timeZoneId,
        DateTimeOffset afterUtc,
        out string normalizedCron,
        out string normalizedTimeZone,
        out DateTimeOffset? nextRunUtc,
        out string? error)
    {
        normalizedCron = (cron ?? string.Empty).Trim();
        normalizedTimeZone = (timeZoneId ?? string.Empty).Trim();
        nextRunUtc = null;
        error = null;

        if (normalizedCron.Length == 0)
        {
            error = "Cron expression is required (five fields, or six fields including seconds).";
            return false;
        }

        if (normalizedTimeZone.Length == 0)
        {
            error = "Time zone is required.";
            return false;
        }

        try
        {
            var fieldCount = normalizedCron.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            var format = fieldCount switch
            {
                5 => CronFormat.Standard,
                6 => CronFormat.IncludeSeconds,
                _ => throw new CronFormatException(
                    "Cron expression must contain five fields, or six fields including seconds."),
            };
            var expression = CronExpression.Parse(normalizedCron, format);
            var zone = TimeZoneInfo.FindSystemTimeZoneById(normalizedTimeZone);
            nextRunUtc = expression
                .GetNextOccurrence(afterUtc.ToUniversalTime(), zone, inclusive: false)?
                .ToUniversalTime();

            if (!nextRunUtc.HasValue)
            {
                error = "Cron expression has no future occurrence in the selected time zone.";
                return false;
            }

            normalizedTimeZone = zone.Id;
            return true;
        }
        catch (CronFormatException ex)
        {
            error = $"Invalid cron expression: {ex.Message}";
            return false;
        }
        catch (TimeZoneNotFoundException)
        {
            error = $"Unknown time zone '{normalizedTimeZone}'.";
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            error = $"Invalid time zone '{normalizedTimeZone}'.";
            return false;
        }
    }

    private ReportValidationResult ValidateCommon(
        string? reportType,
        List<string>? formats,
        double windowHours,
        List<string>? recipients)
    {
        var result = new ReportValidationResult { Value = new ReportDefinition() };

        if (!ReportTypes.TryNormalize(reportType, out var normalizedType))
        {
            result.Errors.Add(
                $"Unsupported report type. Use {ReportTypes.DailyProductionSummary}, " +
                $"{ReportTypes.ShiftPerformance}, or {ReportTypes.OeeDowntime}.");
        }
        else
        {
            result.Value.ReportType = normalizedType;
        }

        if (!double.IsFinite(windowHours) || windowHours < MinWindowHours || windowHours > _options.MaxWindowHours)
        {
            result.Errors.Add(
                $"windowHours must be between {MinWindowHours:G} and {_options.MaxWindowHours:G}.");
        }
        else
        {
            result.Value.WindowHours = windowHours;
        }

        var normalizedFormats = new List<string>();
        foreach (var format in formats ?? new List<string>())
        {
            if (!ReportFormats.TryNormalize(format, out var normalized))
            {
                result.Errors.Add($"Unsupported format '{format}'. Use Pdf or Excel.");
                continue;
            }

            if (!normalizedFormats.Contains(normalized, StringComparer.Ordinal))
            {
                normalizedFormats.Add(normalized);
            }
        }

        if (normalizedFormats.Count == 0)
        {
            result.Errors.Add("At least one format (Pdf or Excel) is required.");
        }
        result.Value.Formats = normalizedFormats;

        var normalizedRecipients = new List<string>();
        foreach (var recipient in recipients ?? new List<string>())
        {
            var raw = (recipient ?? string.Empty).Trim();
            if (raw.Length == 0)
            {
                continue;
            }

            if (raw.Length > 320 || raw.Contains('\r', StringComparison.Ordinal) ||
                raw.Contains('\n', StringComparison.Ordinal) || !MailAddress.TryCreate(raw, out var address))
            {
                result.Errors.Add($"Invalid recipient email address '{raw}'.");
                continue;
            }

            if (!normalizedRecipients.Contains(address.Address, StringComparer.OrdinalIgnoreCase))
            {
                normalizedRecipients.Add(address.Address);
            }
        }

        if (normalizedRecipients.Count > 100)
        {
            result.Errors.Add("A report may have at most 100 recipients.");
        }
        result.Value.Recipients = normalizedRecipients;

        if (result.Errors.Count > 0)
        {
            result.Value = null;
        }

        return result;
    }

    private static ReportValidationResult Invalid(string error) => new()
    {
        Errors = new List<string> { error },
    };
}

/// <summary>
/// Optional leadership/ownership gate. HA integration can replace this registration
/// without coupling the reporting module to a specific election implementation.
/// </summary>
public interface IReportExecutionGate
{
    ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default);
}

public sealed class AlwaysActiveReportExecutionGate : IReportExecutionGate
{
    public ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(true);
}
