using System.Globalization;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Comma-Separated Values (CSV) import/export service for bulk tag management.
/// Uses RFC 4180-compatible format with header row.
/// Complements the existing ExcelService for environments where Excel is not available.
/// Column structure mirrors ExcelService for interchangeability.
/// </summary>
public sealed class CsvService
{
    private readonly ITagRepository _repo;
    private readonly ILogger<CsvService> _logger;

    private static readonly string[] CsvHeaders =
    [
        "Id", "TagId", "Name", "Description", "DataType", "Unit",
        "Protocol", "AdapterInstance", "Address",
        "ScanRateMs", "Deadband", "Enabled",
        "IsCalculated", "Expression", "Writable",
        // Raw→EU ölçekleme (opsiyonel; boş = ölçekleme yok). Eski dosyalarda bu
        // sütunlar bulunmayabilir → içe aktarımda null olarak ele alınır.
        "RawMin", "RawMax", "ScaledMin", "ScaledMax"
    ];

    public CsvService(ITagRepository repo, ILogger<CsvService> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    /// <summary>
    /// Exports all tags as a CSV byte array with BOM for Excel compatibility.
    /// </summary>
    public async Task<byte[]> ExportToCsvAsync(CancellationToken ct = default)
    {
        var tags = await _repo.GetAllAsync(ct);
        var sb = new StringBuilder();

        // BOM for Excel UTF-8 detection
        sb.Append('\uFEFF');

        // Header row
        sb.AppendLine(string.Join(',', CsvHeaders.Select(EscapeCsvField)));

        // Data rows
        foreach (var tag in tags.OrderBy(t => t.TagId, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine(string.Join(',', new[]
            {
                EscapeCsvField((tag.Id ?? 0).ToString(CultureInfo.InvariantCulture)),
                EscapeCsvField(tag.TagId),
                EscapeCsvField(tag.Name ?? string.Empty),
                EscapeCsvField(tag.Description ?? string.Empty),
                EscapeCsvField(tag.DataType ?? string.Empty),
                EscapeCsvField(tag.Unit ?? string.Empty),
                EscapeCsvField(tag.Protocol ?? string.Empty),
                EscapeCsvField(tag.AdapterInstance ?? string.Empty),
                EscapeCsvField(tag.Address ?? string.Empty),
                EscapeCsvField(tag.ScanRateMs.ToString(CultureInfo.InvariantCulture)),
                EscapeCsvField(tag.Deadband.ToString(CultureInfo.InvariantCulture)),
                EscapeCsvField(tag.Enabled ? "Yes" : "No"),
                EscapeCsvField(tag.IsCalculated ? "Yes" : "No"),
                EscapeCsvField(tag.Expression ?? string.Empty),
                EscapeCsvField(tag.Writable ? "Yes" : "No"),
                EscapeCsvField(FormatNullable(tag.RawMin)),
                EscapeCsvField(FormatNullable(tag.RawMax)),
                EscapeCsvField(FormatNullable(tag.ScaledMin)),
                EscapeCsvField(FormatNullable(tag.ScaledMax)),
            }));
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>Nullable ölçek değerini kültürden bağımsız metne çevirir (null → boş).</summary>
    private static string FormatNullable(double? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>
    /// Creates an empty CSV template with headers and one example row.
    /// </summary>
    public byte[] CreateTemplate()
    {
        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.AppendLine(string.Join(',', CsvHeaders.Select(EscapeCsvField)));

        // Example row matching ExcelService template
        sb.AppendLine(string.Join(',', new[]
        {
            EscapeCsvField("0"),
            EscapeCsvField("TAG_001"),
            EscapeCsvField("Motor Speed"),
            EscapeCsvField("Main conveyor motor"),
            EscapeCsvField("float"),
            EscapeCsvField("RPM"),
            EscapeCsvField("ModbusTcp"),
            EscapeCsvField("modbus-gw-1"),
            EscapeCsvField("HR40001"),
            EscapeCsvField("1000"),
            EscapeCsvField("0.5"),
            EscapeCsvField("Yes"),
            EscapeCsvField("No"),
            EscapeCsvField(""),
            EscapeCsvField("No"),
            EscapeCsvField("0"),      // RawMin
            EscapeCsvField("65535"),  // RawMax
            EscapeCsvField("0"),      // ScaledMin
            EscapeCsvField("100"),    // ScaledMax
        }));

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>
    /// Parses a CSV file stream and returns import results.
    /// </summary>
    /// <returns>Tuple of (imported count, updated count, error count) and list of error messages.</returns>
    public async Task<(int Imported, int Updated, int Errors, List<string> ErrorMessages)> ImportFromCsvAsync(
        Stream stream,
        CancellationToken ct = default)
    {
        var imported = 0;
        var updated = 0;
        var errors = 0;
        var errorMessages = new List<string>();

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        // Read header line
        var headerLine = await reader.ReadLineAsync(ct);
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return (0, 0, 1, new List<string> { "CSV file is empty or has no header row." });
        }

        var headers = ParseCsvLine(headerLine);
        var columnMap = MapHeaders(headers);

        if (!columnMap.ContainsKey("TagId"))
        {
            return (0, 0, 1, new List<string> { "CSV must contain a 'TagId' column." });
        }

        var lineNumber = 1; // header was line 1
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;

            try
            {
                var fields = ParseCsvLine(line);
                var tag = ParseTagFromFields(fields, columnMap);

                if (string.IsNullOrWhiteSpace(tag.TagId))
                {
                    errors++;
                    errorMessages.Add($"Line {lineNumber}: TagId is required.");
                    continue;
                }

                // Validate calculated tag expression
                if (tag.IsCalculated && !string.IsNullOrWhiteSpace(tag.Expression))
                {
                    var validation = Scada.ExpressionEvaluator.Validate(tag.Expression);
                    if (!validation.Success)
                    {
                        errors++;
                        errorMessages.Add($"Line {lineNumber} ({tag.TagId}): Invalid expression — {validation.Error}");
                        continue;
                    }
                }

                var existingId = GetLong(fields, columnMap, "Id", 0);
                if (existingId > 0)
                {
                    tag.Id = existingId;
                    await _repo.UpdateAsync(tag, ct);
                    updated++;
                }
                else
                {
                    var existing = await _repo.GetByTagIdAsync(tag.TagId, ct);
                    if (existing is not null)
                    {
                        tag.Id = existing.Id;
                        await _repo.UpdateAsync(tag, ct);
                        updated++;
                    }
                    else
                    {
                        await _repo.AddAsync(tag, ct);
                        imported++;
                    }
                }
            }
            catch (Exception ex)
            {
                errors++;
                errorMessages.Add($"Line {lineNumber}: {ex.Message}");
                _logger.LogWarning(ex, "CSV import error at line {Line}", lineNumber);
            }
        }

        _logger.LogInformation(
            "CSV import complete: {Imported} imported, {Updated} updated, {Errors} errors",
            imported, updated, errors);

        return (imported, updated, errors, errorMessages);
    }

    // ----------------------------------------------------------- Private helpers

    private static Dictionary<string, int> MapHeaders(List<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Count; i++)
        {
            var header = headers[i].Trim();
            if (!string.IsNullOrEmpty(header))
            {
                map[header] = i;
            }
        }
        return map;
    }

    private static TagDefinition ParseTagFromFields(
        List<string> fields,
        Dictionary<string, int> columnMap)
    {
        return new TagDefinition
        {
            TagId = GetField(fields, columnMap, "TagId") ?? string.Empty,
            Name = GetField(fields, columnMap, "Name") ?? string.Empty,
            Description = GetField(fields, columnMap, "Description") ?? string.Empty,
            DataType = GetField(fields, columnMap, "DataType") ?? "float",
            Unit = GetField(fields, columnMap, "Unit") ?? string.Empty,
            Protocol = GetField(fields, columnMap, "Protocol") ?? string.Empty,
            AdapterInstance = GetField(fields, columnMap, "AdapterInstance") ?? string.Empty,
            Address = GetField(fields, columnMap, "Address") ?? string.Empty,
            ScanRateMs = GetInt(fields, columnMap, "ScanRateMs", 1000),
            Deadband = GetDouble(fields, columnMap, "Deadband", 0.5),
            Enabled = !GetField(fields, columnMap, "Enabled")?.Equals("No", StringComparison.OrdinalIgnoreCase) ?? true,
            IsCalculated = GetField(fields, columnMap, "IsCalculated")?.Equals("Yes", StringComparison.OrdinalIgnoreCase) ?? false,
            Expression = GetField(fields, columnMap, "Expression") ?? string.Empty,
            Writable = GetField(fields, columnMap, "Writable")?.Equals("Yes", StringComparison.OrdinalIgnoreCase) ?? false,
            // Raw→EU ölçekleme (opsiyonel; sütun yok veya boşsa null → ölçekleme uygulanmaz).
            RawMin = GetNullableDouble(fields, columnMap, "RawMin"),
            RawMax = GetNullableDouble(fields, columnMap, "RawMax"),
            ScaledMin = GetNullableDouble(fields, columnMap, "ScaledMin"),
            ScaledMax = GetNullableDouble(fields, columnMap, "ScaledMax"),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static double? GetNullableDouble(List<string> fields, Dictionary<string, int> map, string columnName)
    {
        var raw = GetField(fields, map, columnName);
        if (raw is null) return null;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) ? val : (double?)null;
    }

    private static string? GetField(List<string> fields, Dictionary<string, int> map, string columnName)
    {
        if (map.TryGetValue(columnName, out var index) && index < fields.Count)
        {
            var value = fields[index].Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return null;
    }

    private static int GetInt(List<string> fields, Dictionary<string, int> map, string columnName, int defaultValue)
    {
        var raw = GetField(fields, map, columnName);
        if (raw is null) return defaultValue;
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : defaultValue;
    }

    private static double GetDouble(List<string> fields, Dictionary<string, int> map, string columnName, double defaultValue)
    {
        var raw = GetField(fields, map, columnName);
        if (raw is null) return defaultValue;
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) ? val : defaultValue;
    }

    private static long GetLong(List<string> fields, Dictionary<string, int> map, string columnName, long defaultValue)
    {
        var raw = GetField(fields, map, columnName);
        if (raw is null) return defaultValue;
        return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) ? val : defaultValue;
    }

    /// <summary>
    /// Parses a single CSV line respecting RFC 4180 quoting rules.
    /// </summary>
    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    fields.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    /// <summary>
    /// Escapes a field value for CSV output per RFC 4180.
    /// </summary>
    private static string EscapeCsvField(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var needsQuoting = value.Contains(',') ||
                           value.Contains('"') ||
                           value.Contains('\n') ||
                           value.Contains('\r');

        if (needsQuoting)
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}