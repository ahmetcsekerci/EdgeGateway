using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EdgeGateway.Core.Security;

namespace EdgeGateway.Core.Diagnostics;

public sealed record BuildMetadata(string Version, string Commit, DateTimeOffset BuiltAt, int SchemaVersion);
public sealed record SupportBundleReport(string Path, DateTimeOffset CreatedAt, IReadOnlyList<string> Entries);

public sealed record SupportBundleInput(
    BuildMetadata Build,
    IEnumerable<KeyValuePair<string, string?>> Configuration,
    IEnumerable<string> SafeLogLines,
    IReadOnlyDictionary<string, string>? JsonEntries = null);

public static class SupportBundleGenerator
{
    private const int MaximumLogLines = 2_000;
    private const int MaximumLogLineCharacters = 4_000;
    private const int MaximumExtraJsonCharacters = 2_000_000;

    public static Task<SupportBundleReport> CreateAsync(
        string outputPath,
        BuildMetadata build,
        IEnumerable<KeyValuePair<string, string?>> configuration,
        IEnumerable<string> safeLogLines,
        CancellationToken ct = default) =>
        CreateAsync(outputPath, new SupportBundleInput(build, configuration, safeLogLines), ct);

    public static async Task<SupportBundleReport> CreateAsync(
        string outputPath,
        SupportBundleInput input,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Build);
        ArgumentNullException.ThrowIfNull(input.Configuration);
        ArgumentNullException.ThrowIfNull(input.SafeLogLines);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var entries = new List<string>();
        await using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(output, ZipArchiveMode.Create);

        await AddJsonAsync(archive, "build.json", JsonSerializer.Serialize(input.Build), entries, ct);
        await AddJsonAsync(
            archive,
            "configuration-summary.json",
            JsonSerializer.Serialize(SecretRedactor.Redact(input.Configuration)),
            entries,
            ct);

        if (input.JsonEntries is not null)
        {
            foreach (var pair in input.JsonEntries.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var entryName = ValidateEntryName(pair.Key);
                var json = pair.Value ?? "null";
                if (json.Length > MaximumExtraJsonCharacters)
                    throw new InvalidDataException($"Support bundle entry '{entryName}' exceeds the {MaximumExtraJsonCharacters} character safety limit.");
                EnsureValidJson(json, entryName);
                await AddJsonAsync(archive, entryName, json, entries, ct);
            }
        }

        var logEntry = archive.CreateEntry("logs/sanitized.log", CompressionLevel.Optimal);
        await using (var stream = logEntry.Open())
        await using (var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: false))
        {
            foreach (var line in input.SafeLogLines.TakeLast(MaximumLogLines))
            {
                ct.ThrowIfCancellationRequested();
                var bounded = (line ?? string.Empty).Length <= MaximumLogLineCharacters
                    ? line ?? string.Empty
                    : (line ?? string.Empty)[..MaximumLogLineCharacters] + " [TRUNCATED]";
                await writer.WriteLineAsync(RedactLine(bounded).AsMemory(), ct);
            }
        }
        entries.Add(logEntry.FullName);

        return new SupportBundleReport(outputPath, DateTimeOffset.UtcNow, entries);
    }

    private static async Task AddJsonAsync(
        ZipArchive archive,
        string name,
        string json,
        List<string> entries,
        CancellationToken ct)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, Encoding.UTF8, leaveOpen: false);
        await writer.WriteAsync(json.AsMemory(), ct);
        entries.Add(name);
    }

    private static string ValidateEntryName(string value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value.StartsWith("/", StringComparison.Ordinal)
            || value.Contains("..", StringComparison.Ordinal)
            || value.Contains('\\'))
            throw new InvalidDataException("Support bundle entry name is unsafe.");

        var normalized = value.Replace('\\', '/');
        if (!normalized.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Additional support bundle entries must be JSON files.");
        return normalized;
    }

    private static void EnsureValidJson(string value, string name)
    {
        try
        {
            using var _ = JsonDocument.Parse(value);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Support bundle entry '{name}' is not valid JSON.", ex);
        }
    }

    private static string RedactLine(string line) =>
        SecretRedactor.LooksSensitive(line)
            ? "[REDACTED SENSITIVE LOG LINE]"
            : line;
}
