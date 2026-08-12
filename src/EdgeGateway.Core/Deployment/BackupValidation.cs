using System.Security.Cryptography;
using System.Text.Json;

namespace EdgeGateway.Core.Deployment;

public sealed record BackupFileEntry(string RelativePath, long Length, string Sha256);
public sealed record BackupManifest(string Product, string ProductVersion, int SchemaVersion,
    DateTimeOffset CreatedAt, string GatewayId, IReadOnlyList<BackupFileEntry> Files);
public sealed record BackupValidationReport(bool IsValid, IReadOnlyList<string> Errors, BackupManifest? Manifest);

public static class BackupValidator
{
    public static async Task<BackupValidationReport> ValidateAsync(string root, int maximumReadableSchema, CancellationToken ct = default)
    {
        var errors = new List<string>();
        var manifestPath = Path.Combine(root, "backup-manifest.json");
        if (!File.Exists(manifestPath)) return new(false, ["Backup manifest is missing."], null);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(await File.ReadAllTextAsync(manifestPath, ct));
        if (manifest is null) return new(false, ["Backup manifest is invalid."], null);
        if (manifest.SchemaVersion > maximumReadableSchema) errors.Add("Backup schema is newer than this gateway can read; restore is blocked.");
        foreach (var entry in manifest.Files)
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.RelativePath));
            if (!path.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(path)) { errors.Add($"Missing or unsafe file: {entry.RelativePath}"); continue; }
            await using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
            if (stream.Length != entry.Length || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(hash), Convert.FromHexString(entry.Sha256))) errors.Add($"Checksum mismatch: {entry.RelativePath}");
        }
        return new(errors.Count == 0, errors, manifest);
    }
}

public static class UpgradeSafety
{
    public static void EnsureCompatible(int currentSchema, int targetMaximumSchema, bool isLeader, bool haEnabled)
    {
        if (currentSchema > targetMaximumSchema) throw new InvalidOperationException("Downgrade is unsafe for the current schema.");
        if (haEnabled && isLeader) throw new InvalidOperationException("An HA leader must be drained before upgrade.");
    }
}
