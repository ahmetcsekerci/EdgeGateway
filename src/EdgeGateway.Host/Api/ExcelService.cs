using ClosedXML.Excel;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Extensions.Logging;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Etiket tanımları (TagDefinition) için Excel (.xlsx) dışa aktarım ve toplu içe aktarım.
/// ClosedXML kullanır, Native AOT uyumlu.
/// </summary>
public sealed class ExcelService
{
    private readonly ITagRepository _tagRepository;
    private readonly ILogger<ExcelService> _logger;

    public ExcelService(ITagRepository tagRepository, ILogger<ExcelService> logger)
    {
        _tagRepository = tagRepository;
        _logger = logger;
    }

    /// <summary>
    /// Kayıtlı tüm etiket tanımlarını bir .xlsx çalışma kitabına yazar,
    /// dönen byte dizisi dosya olarak kaydedilebilir.
    /// </summary>
    public async Task<byte[]> ExportToExcelAsync(CancellationToken ct = default)
    {
        var tags = await _tagRepository.GetAllAsync(ct);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Tags");

        // Başlık satırı
        var headers = new[] { "Id", "TagId", "Name", "Description", "DataType", "Unit",
                              "Protocol", "AdapterInstance", "Address",
                              "ScanRateMs", "Deadband", "Enabled",
                              "IsCalculated", "Expression", "Writable",
                              "RawMin", "RawMax", "ScaledMin", "ScaledMax",
                              "CreatedAt", "UpdatedAt" };
        for (int i = 0; i < headers.Length; i++)
            ws.Cell(1, i + 1).Value = headers[i];

        // Başlık stil
        var headerRow = ws.Row(1);
        headerRow.Style.Font.Bold = true;
        headerRow.Style.Fill.BackgroundColor = XLColor.LightGray;

        // Veri satırları
        int row = 2;
        foreach (var tag in tags)
        {
            ws.Cell(row, 1).Value = tag.Id ?? 0;
            ws.Cell(row, 2).Value = tag.TagId;
            ws.Cell(row, 3).Value = tag.Name;
            ws.Cell(row, 4).Value = tag.Description ?? string.Empty;
            ws.Cell(row, 5).Value = tag.DataType ?? string.Empty;
            ws.Cell(row, 6).Value = tag.Unit ?? string.Empty;
            ws.Cell(row, 7).Value = tag.Protocol ?? string.Empty;
            ws.Cell(row, 8).Value = tag.AdapterInstance ?? string.Empty;
            ws.Cell(row, 9).Value = tag.Address ?? string.Empty;
            ws.Cell(row, 10).Value = tag.ScanRateMs;
            ws.Cell(row, 11).Value = tag.Deadband;
            ws.Cell(row, 12).Value = tag.Enabled ? "Yes" : "No";
            ws.Cell(row, 13).Value = tag.IsCalculated ? "Yes" : "No";
            ws.Cell(row, 14).Value = tag.Expression ?? string.Empty;
            ws.Cell(row, 15).Value = tag.Writable ? "Yes" : "No";
            ws.Cell(row, 16).Value = tag.RawMin.HasValue ? tag.RawMin.Value : Blank.Value;
            ws.Cell(row, 17).Value = tag.RawMax.HasValue ? tag.RawMax.Value : Blank.Value;
            ws.Cell(row, 18).Value = tag.ScaledMin.HasValue ? tag.ScaledMin.Value : Blank.Value;
            ws.Cell(row, 19).Value = tag.ScaledMax.HasValue ? tag.ScaledMax.Value : Blank.Value;
            ws.Cell(row, 20).Value = tag.CreatedAt.ToString("O");
            ws.Cell(row, 21).Value = tag.UpdatedAt.ToString("O");
            row++;
        }

        // Sütun genişliklerini otomatik ayarla
        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Excel dosyasından etiket tanımlarını içe aktarır.
    /// İlk satır başlık olarak yorumlanır.
    /// "Id" sütunu 0 ise yeni kayıt eklenir, > 0 ise mevcut kayıt güncellenir.
    /// Dönen: (eklenen, güncellenen, hatalı) sayıları.
    /// </summary>
    public async Task<(int Imported, int Updated, int Errors)> ImportFromExcelAsync(
        Stream excelStream, CancellationToken ct = default)
    {
        int imported = 0, updated = 0, errors = 0;

        using var workbook = new XLWorkbook(excelStream);
        var ws = workbook.Worksheet(1); // ilk sayfa
        var rows = ws.RangeUsed()?.RowsUsed().Skip(1); // başlığı atla

        if (rows is null)
            return (0, 0, 0);

        foreach (var xlRow in rows)
        {
            try
            {
                ct.ThrowIfCancellationRequested();

                var tagId = GetString(xlRow, 2);
                if (string.IsNullOrWhiteSpace(tagId))
                {
                    errors++;
                    continue;
                }

                var tag = new TagDefinition
                {
                    TagId = tagId,
                    Name = GetString(xlRow, 3) ?? string.Empty,
                    Description = GetString(xlRow, 4) ?? string.Empty,
                    DataType = GetString(xlRow, 5) ?? "float",
                    Unit = GetString(xlRow, 6) ?? string.Empty,
                    Protocol = GetString(xlRow, 7) ?? string.Empty,
                    AdapterInstance = GetString(xlRow, 8) ?? string.Empty,
                    Address = GetString(xlRow, 9) ?? string.Empty,
                    ScanRateMs = GetInt(xlRow, 10, 1000),
                    Deadband = GetDouble(xlRow, 11, 0.5),
                    Enabled = !GetString(xlRow, 12)?.Equals("No", StringComparison.OrdinalIgnoreCase) ?? true,
                    IsCalculated = GetString(xlRow, 13)?.Equals("Yes", StringComparison.OrdinalIgnoreCase) ?? false,
                    Expression = GetString(xlRow, 14) ?? string.Empty,
                    Writable = GetString(xlRow, 15)?.Equals("Yes", StringComparison.OrdinalIgnoreCase) ?? false,
                    // Raw→EU ölçekleme (opsiyonel; hücre yoksa/boşsa null → ölçekleme uygulanmaz).
                    RawMin = GetNullableDouble(xlRow, 16),
                    RawMax = GetNullableDouble(xlRow, 17),
                    ScaledMin = GetNullableDouble(xlRow, 18),
                    ScaledMax = GetNullableDouble(xlRow, 19),
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                };

                var existingId = GetLong(xlRow, 1, 0);
                if (existingId > 0)
                {
                    tag.Id = existingId;
                    await _tagRepository.UpdateAsync(tag, ct);
                    updated++;
                }
                else
                {
                    await _tagRepository.AddAsync(tag, ct);
                    imported++;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ExcelService: satır içe aktarılırken hata, atlanıyor.");
                errors++;
            }
        }

        _logger.LogInformation(
            "ExcelService: içe aktarım tamamlandı — {Imported} eklendi, {Updated} güncellendi, {Errors} hata.",
            imported, updated, errors);

        return (imported, updated, errors);
    }

    /// <summary>
    /// Etiket şablonu içeren boş bir .xlsx çalışma kitabı oluşturur
    /// (sadece başlık satırı ve bir örnek satır).
    /// </summary>
    public byte[] CreateTemplate()
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Tags");

        var headers = new[] { "Id", "TagId", "Name", "Description", "DataType", "Unit",
                              "Protocol", "AdapterInstance", "Address",
                              "ScanRateMs", "Deadband", "Enabled",
                              "IsCalculated", "Expression", "Writable",
                              "RawMin", "RawMax", "ScaledMin", "ScaledMax" };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        // Örnek satır
        var sample = new[] { "0", "TAG_001", "Motor Speed", "Main conveyor motor",
                             "float", "RPM", "ModbusTcp", "modbus-gw-1", "HR40001",
                             "1000", "0.5", "Yes", "No", "", "No",
                             "0", "65535", "0", "100" };
        for (int i = 0; i < sample.Length; i++)
            ws.Cell(2, i + 1).Value = sample[i];

        ws.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // --- yardımcılar ---

    private static string? GetString(IXLRangeRow row, int col)
    {
        var cell = row.Cell(col);
        return cell.IsEmpty() ? null : cell.GetString();
    }

    private static int GetInt(IXLRangeRow row, int col, int defaultValue)
    {
        var cell = row.Cell(col);
        if (cell.IsEmpty()) return defaultValue;
        return cell.TryGetValue<int>(out var val) ? val : defaultValue;
    }

    private static long GetLong(IXLRangeRow row, int col, long defaultValue)
    {
        var cell = row.Cell(col);
        if (cell.IsEmpty()) return defaultValue;
        return cell.TryGetValue<long>(out var val) ? val : defaultValue;
    }

    private static double GetDouble(IXLRangeRow row, int col, double defaultValue)
    {
        var cell = row.Cell(col);
        if (cell.IsEmpty()) return defaultValue;
        return cell.TryGetValue<double>(out var val) ? val : defaultValue;
    }

    private static double? GetNullableDouble(IXLRangeRow row, int col)
    {
        var cell = row.Cell(col);
        if (cell.IsEmpty()) return null;
        return cell.TryGetValue<double>(out var val) ? val : (double?)null;
    }
}