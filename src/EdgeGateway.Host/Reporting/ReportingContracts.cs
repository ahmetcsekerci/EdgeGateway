using System.Globalization;

namespace EdgeGateway.Host.Reporting;

/// <summary>Supported report identifiers exposed by the reporting API.</summary>
public static class ReportTypes
{
    public const string DailyProductionSummary = "DailyProductionSummary";
    public const string ShiftPerformance = "ShiftPerformance";
    public const string OeeDowntime = "OeeDowntime";

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = (value ?? string.Empty).Trim() switch
        {
            var x when x.Equals(DailyProductionSummary, StringComparison.OrdinalIgnoreCase) => DailyProductionSummary,
            var x when x.Equals(ShiftPerformance, StringComparison.OrdinalIgnoreCase) => ShiftPerformance,
            var x when x.Equals(OeeDowntime, StringComparison.OrdinalIgnoreCase) => OeeDowntime,
            _ => string.Empty,
        };

        return normalized.Length > 0;
    }

    public static string GetTitle(string reportType) => reportType switch
    {
        DailyProductionSummary => "Daily Production Summary",
        ShiftPerformance => "Shift Performance",
        OeeDowntime => "OEE and Downtime Analysis",
        _ => reportType,
    };
}

/// <summary>Supported artifact formats exposed by the reporting API.</summary>
public static class ReportFormats
{
    public const string Pdf = "Pdf";
    public const string Excel = "Excel";

    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = (value ?? string.Empty).Trim() switch
        {
            var x when x.Equals(Pdf, StringComparison.OrdinalIgnoreCase) => Pdf,
            var x when x.Equals(Excel, StringComparison.OrdinalIgnoreCase) ||
                           x.Equals("Xlsx", StringComparison.OrdinalIgnoreCase) => Excel,
            _ => string.Empty,
        };

        return normalized.Length > 0;
    }

    public static string GetExtension(string format) => format switch
    {
        Pdf => ".pdf",
        Excel => ".xlsx",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported report format."),
    };

    public static string GetContentType(string format) => format switch
    {
        Pdf => "application/pdf",
        Excel => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        _ => "application/octet-stream",
    };
}

public static class ReportRunStatuses
{
    public const string Running = "Running";
    public const string Success = "Success";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";
}

/// <summary>
/// Reporting runtime settings. Relative report directories are resolved against the
/// host content root. QuestPDF defaults to the Community license; deployments that
/// require Professional or Enterprise terms must explicitly set
/// <c>Reporting:QuestPdfLicense</c> accordingly.
/// </summary>
public sealed class ReportingOptions
{
    public const string SectionName = "Reporting";

    public string ReportsDirectory { get; set; } = "reports";

    /// <summary>Community (default), Professional, or Enterprise.</summary>
    public string QuestPdfLicense { get; set; } = "Community";

    public int SchedulerPollSeconds { get; set; } = 15;
    public int ClaimLeaseMinutes { get; set; } = 30;
    public int MaxConcurrentGenerations { get; set; } = 2;
    public double MaxWindowHours { get; set; } = 744;
    public int MaxSensorSeries { get; set; } = 50;
    public int MaxAlarmRows { get; set; } = 100;
    public string EmailSubjectPrefix { get; set; } = "EdgeGateway Report";
}

/// <summary>Request body for POST/PUT schedule operations.</summary>
public sealed class ReportScheduleRequest
{
    public string Name { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; } = 24;
    public List<string> Recipients { get; set; } = new();
    public string CronExpression { get; set; } = "0 6 * * *";
    public string TimeZoneId { get; set; } = "UTC";
    public bool Enabled { get; set; } = true;
}

/// <summary>Request body for an immediate report generation.</summary>
public sealed class ReportGenerateRequest
{
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; } = 24;
    public List<string> Recipients { get; set; } = new();
}

/// <summary>Concrete validation response used by Native AOT JSON serialization.</summary>
public sealed class ReportValidationErrorResponse
{
    public string Error { get; set; } = "Validation failed.";
    public List<string> Details { get; set; } = new();
}

/// <summary>Persisted schedule returned by the API.</summary>
public sealed class ReportScheduleDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
    public string CronExpression { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "UTC";
    public bool Enabled { get; set; }
    public DateTimeOffset? NextRunAtUtc { get; set; }
    public DateTimeOffset? LastRunAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>Generation audit entry returned by the API.</summary>
public sealed class ReportLogDto
{
    public string Id { get; set; } = string.Empty;
    public string? ScheduleId { get; set; }
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public List<string> AvailableFormats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
    public string Status { get; set; } = ReportRunStatuses.Running;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public long DurationMs { get; set; }
    public bool? EmailSuccess { get; set; }
    public string? EmailMessage { get; set; }
    public string? ErrorMessage { get; set; }
}

/// <summary>Validated, normalized definition shared by manual and scheduled runs.</summary>
public sealed class ReportDefinition
{
    public string Name { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
    public string? CronExpression { get; set; }
    public string? TimeZoneId { get; set; }
    public bool Enabled { get; set; }
    public DateTimeOffset? NextRunAtUtc { get; set; }
}

public sealed class ReportValidationResult
{
    public ReportDefinition? Value { get; set; }
    public List<string> Errors { get; set; } = new();
    public bool IsValid => Value is not null && Errors.Count == 0;
}

/// <summary>Internal persistence model for an atomically claimed schedule.</summary>
public sealed class ReportScheduleRecord
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
    public string CronExpression { get; set; } = string.Empty;
    public string TimeZoneId { get; set; } = "UTC";
    public bool Enabled { get; set; }
    public DateTimeOffset? NextRunAtUtc { get; set; }
    public DateTimeOffset? LastRunAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string? ClaimToken { get; set; }

    public ReportDefinition ToDefinition() => new()
    {
        Name = Name,
        ReportType = ReportType,
        Formats = new List<string>(Formats),
        WindowHours = WindowHours,
        Recipients = new List<string>(Recipients),
        CronExpression = CronExpression,
        TimeZoneId = TimeZoneId,
        Enabled = Enabled,
        NextRunAtUtc = NextRunAtUtc,
    };

    public ReportScheduleDto ToDto() => new()
    {
        Id = Id,
        Name = Name,
        ReportType = ReportType,
        Formats = new List<string>(Formats),
        WindowHours = WindowHours,
        Recipients = new List<string>(Recipients),
        CronExpression = CronExpression,
        TimeZoneId = TimeZoneId,
        Enabled = Enabled,
        NextRunAtUtc = NextRunAtUtc,
        LastRunAtUtc = LastRunAtUtc,
        CreatedAtUtc = CreatedAtUtc,
        UpdatedAtUtc = UpdatedAtUtc,
    };
}

/// <summary>Internal persistence model for report audit entries and download paths.</summary>
public sealed class ReportLogRecord
{
    public string Id { get; set; } = string.Empty;
    public string? ScheduleId { get; set; }
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
    public string Status { get; set; } = ReportRunStatuses.Running;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public long DurationMs { get; set; }
    public string? PdfPath { get; set; }
    public string? ExcelPath { get; set; }
    public bool? EmailSuccess { get; set; }
    public string? EmailMessage { get; set; }
    public string? ErrorMessage { get; set; }

    public ReportLogDto ToDto()
    {
        var available = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(PdfPath)) available.Add(ReportFormats.Pdf);
        if (!string.IsNullOrWhiteSpace(ExcelPath)) available.Add(ReportFormats.Excel);

        return new ReportLogDto
        {
            Id = Id,
            ScheduleId = ScheduleId,
            ReportType = ReportType,
            Formats = new List<string>(Formats),
            AvailableFormats = available,
            WindowHours = WindowHours,
            Recipients = new List<string>(Recipients),
            Status = Status,
            StartedAtUtc = StartedAtUtc,
            CompletedAtUtc = CompletedAtUtc,
            DurationMs = DurationMs,
            EmailSuccess = EmailSuccess,
            EmailMessage = EmailMessage,
            ErrorMessage = ErrorMessage,
        };
    }
}

public sealed class ReportGenerationCommand
{
    public string? ScheduleId { get; set; }
    public string ReportType { get; set; } = string.Empty;
    public List<string> Formats { get; set; } = new();
    public double WindowHours { get; set; }
    public List<string> Recipients { get; set; } = new();
}

internal static class ReportingValueCodec
{
    public static string EncodeFormats(IEnumerable<string> values) => string.Join(',', values);

    public static List<string> DecodeFormats(string? value) =>
        (value ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    public static string EncodeRecipients(IEnumerable<string> values) => string.Join('\n', values);

    public static List<string> DecodeRecipients(string? value) =>
        (value ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    public static string ToIso(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static string? ToIso(DateTimeOffset? value) => value.HasValue ? ToIso(value.Value) : null;

    public static DateTimeOffset ParseIso(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public static DateTimeOffset? ParseNullableIso(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : ParseIso(value);
}
