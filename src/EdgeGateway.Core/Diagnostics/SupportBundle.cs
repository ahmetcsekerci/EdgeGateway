using System.IO.Compression;
using System.Text.Json;
using EdgeGateway.Core.Security;

namespace EdgeGateway.Core.Diagnostics;

public sealed record BuildMetadata(string Version, string Commit, DateTimeOffset BuiltAt, int SchemaVersion);
public sealed record SupportBundleReport(string Path, DateTimeOffset CreatedAt, IReadOnlyList<string> Entries);

public static class SupportBundleGenerator
{
    public static async Task<SupportBundleReport> CreateAsync(string outputPath, BuildMetadata build,
        IEnumerable<KeyValuePair<string, string?>> configuration, IEnumerable<string> safeLogLines, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var entries = new List<string>();
        await using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(output, ZipArchiveMode.Create);
        async Task AddJson(string name, object value) { var e=archive.CreateEntry(name,CompressionLevel.Optimal); await using var s=e.Open(); await JsonSerializer.SerializeAsync(s,value,value.GetType(),cancellationToken:ct); entries.Add(name); }
        await AddJson("build.json", build);
        await AddJson("configuration-summary.json", SecretRedactor.Redact(configuration));
        var logEntry=archive.CreateEntry("logs/sanitized.log",CompressionLevel.Optimal); await using(var stream=logEntry.Open()) await using(var writer=new StreamWriter(stream)) foreach(var line in safeLogLines.TakeLast(2000)) await writer.WriteLineAsync(RedactLine(line)); entries.Add(logEntry.FullName);
        return new(outputPath,DateTimeOffset.UtcNow,entries);
    }
    private static string RedactLine(string line) => line.Contains("password",StringComparison.OrdinalIgnoreCase) || line.Contains("secret",StringComparison.OrdinalIgnoreCase) || line.Contains("token",StringComparison.OrdinalIgnoreCase) ? "[REDACTED SENSITIVE LOG LINE]" : line;
}
