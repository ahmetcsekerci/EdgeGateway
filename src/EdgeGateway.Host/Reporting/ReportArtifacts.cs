using ClosedXML.Excel;
using Microsoft.Extensions.Hosting;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace EdgeGateway.Host.Reporting;

public sealed class ReportArtifactTarget
{
    public string Format { get; set; } = string.Empty;
    public string TemporaryPath { get; set; } = string.Empty;
    public string FinalPath { get; set; } = string.Empty;
}

/// <summary>Creates and validates artifact paths inside one option-controlled root.</summary>
public sealed class ReportArtifactStore
{
    private readonly string _rootWithSeparator;
    private readonly StringComparison _pathComparison;

    public ReportArtifactStore(ReportingOptions options, IHostEnvironment environment)
    {
        var configured = string.IsNullOrWhiteSpace(options.ReportsDirectory)
            ? "reports"
            : options.ReportsDirectory.Trim();
        RootDirectory = Path.GetFullPath(Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(environment.ContentRootPath, configured));
        Directory.CreateDirectory(RootDirectory);

        _rootWithSeparator = RootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        _pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
    }

    public string RootDirectory { get; }

    public ReportArtifactTarget CreateTarget(
        string reportType,
        string logId,
        string format,
        DateTimeOffset generatedAtUtc)
    {
        if (!ReportFormats.TryNormalize(format, out var normalizedFormat))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported report format.");
        }

        var safeType = SanitizeFileComponent(reportType);
        var safeId = SanitizeFileComponent(logId);
        var extension = ReportFormats.GetExtension(normalizedFormat);
        var stamp = generatedAtUtc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");
        var finalName = $"{safeType}-{stamp}-{safeId}{extension}";
        var temporaryName = $".{safeType}-{safeId}-{Guid.NewGuid():N}.tmp{extension}";
        var finalPath = Path.GetFullPath(Path.Combine(RootDirectory, finalName));
        var temporaryPath = Path.GetFullPath(Path.Combine(RootDirectory, temporaryName));

        if (!IsWithinRoot(finalPath) || !IsWithinRoot(temporaryPath))
        {
            throw new InvalidOperationException("Generated report path escaped the configured reports directory.");
        }

        return new ReportArtifactTarget
        {
            Format = normalizedFormat,
            FinalPath = finalPath,
            TemporaryPath = temporaryPath,
        };
    }

    public void Commit(ReportArtifactTarget target)
    {
        if (!IsWithinRoot(target.TemporaryPath) || !IsWithinRoot(target.FinalPath))
        {
            throw new InvalidOperationException("Artifact move target is outside the configured reports directory.");
        }

        File.Move(target.TemporaryPath, target.FinalPath, overwrite: false);
    }

    public bool TryResolveStoredPath(string? storedPath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(storedPath)) return false;

        try
        {
            var candidate = Path.GetFullPath(storedPath);
            if (!IsWithinRoot(candidate)) return false;
            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public void Cleanup(IEnumerable<ReportArtifactTarget> targets)
    {
        foreach (var target in targets)
        {
            DeleteOwnedFile(target.TemporaryPath);
            DeleteOwnedFile(target.FinalPath);
        }
    }

    private void DeleteOwnedFile(string path)
    {
        try
        {
            if (IsWithinRoot(path) && File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup. The audit log still records the failed run.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup. The audit log still records the failed run.
        }
    }

    private bool IsWithinRoot(string path) =>
        Path.GetFullPath(path).StartsWith(_rootWithSeparator, _pathComparison);

    private static string SanitizeFileComponent(string value)
    {
        var chars = (value ?? string.Empty)
            .Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-')
            .ToArray();
        var sanitized = new string(chars).Trim('-');
        return sanitized.Length == 0 ? "report" : sanitized[..Math.Min(sanitized.Length, 80)];
    }
}

/// <summary>Renders report datasets to QuestPDF and ClosedXML artifacts.</summary>
public sealed class ReportArtifactRenderer
{
    private const string Navy = "#0F172A";
    private const string Slate = "#334155";
    private const string LightSlate = "#E2E8F0";
    private const string Blue = "#2563EB";
    private const string Green = "#16A34A";
    private const string Amber = "#D97706";
    private const string Red = "#DC2626";

    public ReportArtifactRenderer(ReportingOptions options)
    {
        QuestPDF.Settings.License = ParseLicense(options.QuestPdfLicense);
    }

    public Task RenderAsync(
        string format,
        ReportDataSet data,
        string temporaryPath,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (format == ReportFormats.Pdf)
            {
                GeneratePdf(data, temporaryPath);
            }
            else if (format == ReportFormats.Excel)
            {
                GenerateExcel(data, temporaryPath);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported report format.");
            }
            cancellationToken.ThrowIfCancellationRequested();
        }, cancellationToken);
    }

    private static LicenseType ParseLicense(string? configured) =>
        (configured ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "community" or "" => LicenseType.Community,
            "professional" => LicenseType.Professional,
            "enterprise" => LicenseType.Enterprise,
            _ => throw new InvalidOperationException(
                "Reporting:QuestPdfLicense must be Community, Professional, or Enterprise."),
        };

    private static void GeneratePdf(ReportDataSet data, string path)
    {
        Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                // Lato is bundled with QuestPDF, unlike Arial which is commonly absent
                // from minimal Linux/container images.
                page.DefaultTextStyle(style => style.FontSize(9).FontFamily(Fonts.Lato).FontColor(Navy));

                page.Header().Column(header =>
                {
                    header.Spacing(4);
                    header.Item().Text(data.Title).FontSize(20).Bold().FontColor(Navy);
                    header.Item().Text(
                            $"{data.WindowStartUtc:yyyy-MM-dd HH:mm} UTC — {data.WindowEndUtc:yyyy-MM-dd HH:mm} UTC")
                        .FontSize(9).FontColor(Slate);
                    header.Item().PaddingTop(6).LineHorizontal(2).LineColor(Blue);
                });

                page.Content().PaddingVertical(14).Column(column =>
                {
                    column.Spacing(12);
                    column.Item().Element(container => ComposeOeeSummary(container, data));

                    if (data.ReportType == ReportTypes.DailyProductionSummary)
                    {
                        column.Item().Element(container => ComposeProductionSummary(container, data));
                        column.Item().Element(container => ComposeSensorStatistics(container, data.SensorStatistics));
                        column.Item().Element(container => ComposeAlarmEvents(container, data));
                    }
                    else if (data.ReportType == ReportTypes.ShiftPerformance)
                    {
                        column.Item().Element(container => ComposeProductionSummary(container, data));
                        column.Item().Element(container => ComposeHourlyPerformance(container, data.HourlyPerformance));
                        column.Item().Element(container => ComposeAlarmEvents(container, data));
                    }
                    else
                    {
                        column.Item().Element(container => ComposeDowntime(container, data.Downtime));
                        column.Item().Element(container => ComposeAlarmEvents(container, data));
                    }
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text($"Generated {data.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} UTC")
                        .FontSize(8).FontColor(Slate);
                    row.AutoItem().Text(text =>
                    {
                        text.Span("Page ").FontSize(8).FontColor(Slate);
                        text.CurrentPageNumber().FontSize(8).FontColor(Slate);
                        text.Span(" / ").FontSize(8).FontColor(Slate);
                        text.TotalPages().FontSize(8).FontColor(Slate);
                    });
                });
            });
        }).GeneratePdf(path);
    }

    private static void ComposeOeeSummary(IContainer container, ReportDataSet data)
    {
        container.Column(column =>
        {
            column.Spacing(6);
            column.Item().Text("Overall Equipment Effectiveness").FontSize(12).Bold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });

                KpiCell(table, "OEE", data.Oee.OeePercent, Blue);
                KpiCell(table, "Availability", data.Oee.AvailabilityPercent, Green);
                KpiCell(table, "Performance", data.Oee.PerformancePercent, Amber);
                KpiCell(table, "Quality", data.Oee.QualityPercent, Red);
            });
            column.Item().Text(
                    $"Data coverage {data.Oee.DataCoveragePercent:N1}% · " +
                    $"planned {data.Oee.PlannedProductionMinutes:N1} min · " +
                    $"evaluated {data.Oee.EvaluatedProductionMinutes:N1} min · " +
                    $"unknown telemetry {data.Oee.UnknownStateMinutes:N1} min")
                .FontSize(8)
                .FontColor(Slate);
        });
    }

    private static void KpiCell(TableDescriptor table, string label, double value, string color)
    {
        table.Cell().PaddingRight(5).Border(1).BorderColor(LightSlate).Background("#F8FAFC")
            .Padding(8).Column(column =>
            {
                column.Item().Text(label).FontSize(8).FontColor(Slate);
                column.Item().Text($"{value:N1}%").FontSize(16).Bold().FontColor(color);
            });
    }

    private static void ComposeProductionSummary(IContainer container, ReportDataSet data)
    {
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().Text("Production Summary").FontSize(12).Bold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });
                HeaderRow(table, "Produced", "Good", "Defective", "Active tags", "Sensor samples");
                DataRow(table,
                    data.Production.ProducedParts.ToString("N0"),
                    data.Production.GoodParts.ToString("N0"),
                    data.Production.DefectiveParts.ToString("N0"),
                    data.Production.ActiveTags.ToString("N0"),
                    data.Production.SensorSamples.ToString("N0"));
            });
        });
    }

    private static void ComposeSensorStatistics(IContainer container, List<SensorStatisticData> rows)
    {
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().Text("Sensor Statistics").FontSize(12).Bold();
            if (rows.Count == 0)
            {
                column.Item().Text("No sensor samples were recorded in this window.").Italic().FontColor(Slate);
                return;
            }

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2);
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });
                HeaderRow(table, "Tag", "Samples", "Minimum", "Average", "Maximum");
                foreach (var row in rows.Take(25))
                {
                    DataRow(table, row.TagId, row.Samples.ToString("N0"), row.Minimum.ToString("N3"),
                        row.Average.ToString("N3"), row.Maximum.ToString("N3"));
                }
            });
        });
    }

    private static void ComposeHourlyPerformance(IContainer container, List<HourlyPerformanceData> rows)
    {
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().Text("Hourly Performance").FontSize(12).Bold();
            if (rows.Count == 0)
            {
                column.Item().Text("No hourly production data was recorded.").Italic().FontColor(Slate);
                return;
            }

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2);
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                });
                HeaderRow(table, "Hour (UTC)", "Produced", "Good", "Run %", "Samples");
                foreach (var row in rows.TakeLast(24))
                {
                    DataRow(table, row.HourUtc.ToString("yyyy-MM-dd HH:mm"),
                        row.ProducedParts.ToString("N0"), row.GoodParts.ToString("N0"),
                        row.RunPercent.ToString("N1"), row.Samples.ToString("N0"));
                }
            });
        });
    }

    private static void ComposeDowntime(IContainer container, List<DowntimeData> rows)
    {
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().Text("Downtime Breakdown").FontSize(12).Bold();
            if (rows.Count == 0)
            {
                column.Item().Text("No downtime was detected in this window.").Italic().FontColor(Slate);
                return;
            }

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(3);
                    columns.RelativeColumn();
                    columns.RelativeColumn(2);
                });
                HeaderRow(table, "Reason", "Minutes", "Source");
                foreach (var row in rows)
                {
                    DataRow(table, row.Reason, row.Minutes.ToString("N1"), row.Source);
                }
            });
        });
    }

    private static void ComposeAlarmEvents(IContainer container, ReportDataSet data)
    {
        container.Column(column =>
        {
            column.Spacing(5);
            column.Item().Text(
                    $"Alarm Events — {data.AlarmSummary.Total} total, {data.AlarmSummary.Active} active, " +
                    $"{data.AlarmSummary.Critical} critical")
                .FontSize(12).Bold();

            if (data.AlarmEvents.Count == 0)
            {
                column.Item().Text("No alarms were triggered in this window.").Italic().FontColor(Slate);
                return;
            }

            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2);
                    columns.RelativeColumn(2);
                    columns.RelativeColumn();
                    columns.RelativeColumn();
                    columns.RelativeColumn(2);
                });
                HeaderRow(table, "Rule", "Tag", "Severity", "State", "Triggered (UTC)");
                foreach (var row in data.AlarmEvents.Take(30))
                {
                    DataRow(table, row.RuleName, row.TagId, row.Severity, row.State,
                        row.TriggeredAtUtc.ToString("yyyy-MM-dd HH:mm"));
                }
            });
        });
    }

    private static void HeaderRow(TableDescriptor table, params string[] values)
    {
        foreach (var value in values)
        {
            table.Cell().Background(Navy).Padding(5).Text(value).Bold().FontColor(Colors.White);
        }
    }

    private static void DataRow(TableDescriptor table, params string[] values)
    {
        foreach (var value in values)
        {
            table.Cell().BorderBottom(1).BorderColor(LightSlate).Padding(5).Text(value ?? string.Empty);
        }
    }

    private static void GenerateExcel(ReportDataSet data, string path)
    {
        using var workbook = new XLWorkbook();
        AddSummarySheet(workbook, data);
        AddSensorSheet(workbook, data.SensorStatistics);
        AddHourlySheet(workbook, data.HourlyPerformance);
        AddAlarmSheet(workbook, data.AlarmEvents);
        AddDowntimeSheet(workbook, data.Downtime);
        workbook.SaveAs(path);
    }

    private static void AddSummarySheet(XLWorkbook workbook, ReportDataSet data)
    {
        var sheet = workbook.Worksheets.Add("Summary");
        sheet.Cell("A1").Value = data.Title;
        sheet.Range("A1:F1").Merge().Style
            .Font.SetBold().Font.SetFontSize(18).Font.SetFontColor(XLColor.White)
            .Fill.SetBackgroundColor(XLColor.FromHtml(Navy));
        sheet.Cell("A2").Value = "Window (UTC)";
        sheet.Cell("B2").Value = $"{data.WindowStartUtc:yyyy-MM-dd HH:mm} — {data.WindowEndUtc:yyyy-MM-dd HH:mm}";
        sheet.Cell("A3").Value = "Generated (UTC)";
        sheet.Cell("B3").Value = data.GeneratedAtUtc.UtcDateTime;
        sheet.Cell("B3").Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";

        WriteKeyValue(sheet, 5, "OEE", data.Oee.OeePercent, "0.0\"%\"");
        WriteKeyValue(sheet, 6, "Availability", data.Oee.AvailabilityPercent, "0.0\"%\"");
        WriteKeyValue(sheet, 7, "Performance", data.Oee.PerformancePercent, "0.0\"%\"");
        WriteKeyValue(sheet, 8, "Quality", data.Oee.QualityPercent, "0.0\"%\"");
        WriteKeyValue(sheet, 9, "Run minutes", data.Oee.ActualRunMinutes, "0.0");
        WriteKeyValue(sheet, 10, "Downtime minutes", data.Oee.DowntimeMinutes, "0.0");
        WriteKeyValue(sheet, 11, "Data coverage", data.Oee.DataCoveragePercent, "0.0\"%\"");
        WriteKeyValue(sheet, 12, "Planned production minutes", data.Oee.PlannedProductionMinutes, "0.0");
        WriteKeyValue(sheet, 13, "Evaluated production minutes", data.Oee.EvaluatedProductionMinutes, "0.0");
        WriteKeyValue(sheet, 14, "Unknown telemetry minutes", data.Oee.UnknownStateMinutes, "0.0");

        WriteKeyValue(sheet, 5, "Produced parts", data.Production.ProducedParts, "0", 4);
        WriteKeyValue(sheet, 6, "Good parts", data.Production.GoodParts, "0", 4);
        WriteKeyValue(sheet, 7, "Defective parts", data.Production.DefectiveParts, "0", 4);
        WriteKeyValue(sheet, 8, "Active tags", data.Production.ActiveTags, "0", 4);
        WriteKeyValue(sheet, 9, "Sensor samples", data.Production.SensorSamples, "0", 4);
        WriteKeyValue(sheet, 10, "Alarm events", data.AlarmSummary.Total, "0", 4);

        sheet.Range("A5:B14").Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        sheet.Range("D5:E10").Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        sheet.Columns("A:F").AdjustToContents();
        sheet.SheetView.FreezeRows(1);
    }

    private static void AddSensorSheet(XLWorkbook workbook, List<SensorStatisticData> rows)
    {
        var sheet = workbook.Worksheets.Add("Sensor Statistics");
        WriteHeaders(sheet, "Tag", "Samples", "Minimum", "Average", "Maximum", "First sample UTC", "Last sample UTC");
        var rowIndex = 2;
        foreach (var item in rows)
        {
            sheet.Cell(rowIndex, 1).Value = item.TagId;
            sheet.Cell(rowIndex, 2).Value = item.Samples;
            sheet.Cell(rowIndex, 3).Value = item.Minimum;
            sheet.Cell(rowIndex, 4).Value = item.Average;
            sheet.Cell(rowIndex, 5).Value = item.Maximum;
            sheet.Cell(rowIndex, 6).Value = item.FirstSampleUtc.UtcDateTime;
            sheet.Cell(rowIndex, 7).Value = item.LastSampleUtc.UtcDateTime;
            rowIndex++;
        }
        sheet.Columns(3, 5).Style.NumberFormat.Format = "0.000";
        sheet.Columns(6, 7).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
        FinishDataSheet(sheet, rowIndex - 1, 7);
    }

    private static void AddHourlySheet(XLWorkbook workbook, List<HourlyPerformanceData> rows)
    {
        var sheet = workbook.Worksheets.Add("Hourly Performance");
        WriteHeaders(sheet, "Hour UTC", "Produced", "Good", "Run %", "Samples");
        var rowIndex = 2;
        foreach (var item in rows)
        {
            sheet.Cell(rowIndex, 1).Value = item.HourUtc.UtcDateTime;
            sheet.Cell(rowIndex, 2).Value = item.ProducedParts;
            sheet.Cell(rowIndex, 3).Value = item.GoodParts;
            sheet.Cell(rowIndex, 4).Value = item.RunPercent;
            sheet.Cell(rowIndex, 5).Value = item.Samples;
            rowIndex++;
        }
        sheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        sheet.Column(4).Style.NumberFormat.Format = "0.0\"%\"";
        FinishDataSheet(sheet, rowIndex - 1, 5);
    }

    private static void AddAlarmSheet(XLWorkbook workbook, List<AlarmEventData> rows)
    {
        var sheet = workbook.Worksheets.Add("Alarm Events");
        WriteHeaders(sheet, "ID", "Tag", "Rule", "Severity", "State", "Trigger value", "Threshold", "Triggered UTC", "Cleared UTC");
        var rowIndex = 2;
        foreach (var item in rows)
        {
            sheet.Cell(rowIndex, 1).Value = item.Id;
            sheet.Cell(rowIndex, 2).Value = item.TagId;
            sheet.Cell(rowIndex, 3).Value = item.RuleName;
            sheet.Cell(rowIndex, 4).Value = item.Severity;
            sheet.Cell(rowIndex, 5).Value = item.State;
            sheet.Cell(rowIndex, 6).Value = item.TriggerValue;
            sheet.Cell(rowIndex, 7).Value = item.ThresholdValue;
            sheet.Cell(rowIndex, 8).Value = item.TriggeredAtUtc.UtcDateTime;
            if (item.ClearedAtUtc.HasValue) sheet.Cell(rowIndex, 9).Value = item.ClearedAtUtc.Value.UtcDateTime;
            rowIndex++;
        }
        sheet.Columns(6, 7).Style.NumberFormat.Format = "0.000";
        sheet.Columns(8, 9).Style.DateFormat.Format = "yyyy-mm-dd hh:mm:ss";
        FinishDataSheet(sheet, rowIndex - 1, 9);
    }

    private static void AddDowntimeSheet(XLWorkbook workbook, List<DowntimeData> rows)
    {
        var sheet = workbook.Worksheets.Add("Downtime");
        WriteHeaders(sheet, "Reason", "Minutes", "Source");
        var rowIndex = 2;
        foreach (var item in rows)
        {
            sheet.Cell(rowIndex, 1).Value = item.Reason;
            sheet.Cell(rowIndex, 2).Value = item.Minutes;
            sheet.Cell(rowIndex, 3).Value = item.Source;
            rowIndex++;
        }
        sheet.Column(2).Style.NumberFormat.Format = "0.0";
        FinishDataSheet(sheet, rowIndex - 1, 3);
    }

    private static void WriteKeyValue(
        IXLWorksheet sheet,
        int row,
        string label,
        object value,
        string numberFormat,
        int column = 1)
    {
        sheet.Cell(row, column).Value = label;
        sheet.Cell(row, column).Style.Font.Bold = true;
        sheet.Cell(row, column + 1).Value = XLCellValue.FromObject(value);
        sheet.Cell(row, column + 1).Style.NumberFormat.Format = numberFormat;
    }

    private static void WriteHeaders(IXLWorksheet sheet, params string[] values)
    {
        for (var column = 0; column < values.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = values[column];
        }
        sheet.Range(1, 1, 1, values.Length).Style
            .Font.SetBold().Font.SetFontColor(XLColor.White)
            .Fill.SetBackgroundColor(XLColor.FromHtml(Navy));
    }

    private static void FinishDataSheet(IXLWorksheet sheet, int lastRow, int lastColumn)
    {
        sheet.SheetView.FreezeRows(1);
        if (lastRow >= 1) sheet.Range(1, 1, Math.Max(1, lastRow), lastColumn).SetAutoFilter();
        sheet.Columns(1, lastColumn).AdjustToContents();
        foreach (var column in sheet.ColumnsUsed())
        {
            if (column.Width > 55) column.Width = 55;
        }
    }
}
