using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Host.Deployment;

public sealed record RecoveryAuditEntry(
    int FormatVersion,
    string EventId,
    DateTimeOffset AtUtc,
    string Actor,
    string Action,
    string Outcome,
    string? PlanId,
    string? BackupFile,
    string? Sha256,
    string? Reason,
    string? Detail,
    string? PreviousHash,
    string EntryHash);

public sealed record RecoveryAuditHistory(
    IReadOnlyList<RecoveryAuditEntry> Entries,
    bool IntegrityValid,
    string? IntegrityError,
    int TotalEntries);

/// <summary>
/// Append-only, SHA-256 chained recovery audit ledger. The chain is not intended to
/// replace external SIEM/WORM logging, but it makes local after-the-fact modification
/// visible to operators and support tooling.
/// </summary>
public sealed class RecoveryAuditStore(IConfiguration configuration, TimeProvider timeProvider)
{
    public const int CurrentFormatVersion = 1;
    private const int MaximumLedgerEntries = 50_000;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<RecoveryAuditEntry> AppendAsync(
        string actor,
        string action,
        string outcome,
        string? planId = null,
        string? backupFile = null,
        string? sha256 = null,
        string? reason = null,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        actor = Normalize(actor, "system", 128);
        action = Normalize(action, "Unknown", 96);
        outcome = Normalize(outcome, "Unknown", 64);
        planId = NormalizeOptional(planId, 128);
        backupFile = NormalizeOptional(backupFile, 260);
        sha256 = NormalizeOptional(sha256, 128);
        reason = NormalizeOptional(reason, 500);
        detail = NormalizeOptional(detail, 1000);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LedgerPath())!);
            var existing = await ReadAndValidateUnlockedAsync(limit: 1, cancellationToken);
            if (!existing.IntegrityValid)
                throw new InvalidDataException($"Recovery audit ledger integrity check failed: {existing.IntegrityError}");
            if (existing.TotalEntries >= MaximumLedgerEntries)
                throw new InvalidDataException($"Recovery audit ledger reached the {MaximumLedgerEntries} entry safety limit. Export and rotate it before another recovery action.");

            var previousHash = existing.Entries.FirstOrDefault()?.EntryHash;
            var eventId = Guid.NewGuid().ToString("N");
            var atUtc = timeProvider.GetUtcNow();
            var hash = ComputeHash(
                CurrentFormatVersion, eventId, atUtc, actor, action, outcome,
                planId, backupFile, sha256, reason, detail, previousHash);
            var entry = new RecoveryAuditEntry(
                CurrentFormatVersion,
                eventId,
                atUtc,
                actor,
                action,
                outcome,
                planId,
                backupFile,
                sha256,
                reason,
                detail,
                previousHash,
                hash);

            var line = JsonSerializer.Serialize(entry, RecoveryAuditJsonContext.Default.RecoveryAuditEntry) + Environment.NewLine;
            await File.AppendAllTextAsync(LedgerPath(), line, Encoding.UTF8, cancellationToken);
            return entry;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RecoveryAuditHistory> ReadAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit), "Audit history limit must be between 1 and 500.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadAndValidateUnlockedAsync(limit, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<RecoveryAuditHistory> ReadAndValidateUnlockedAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        var path = LedgerPath();
        if (!File.Exists(path)) return new RecoveryAuditHistory([], true, null, 0);

        var recent = new Queue<RecoveryAuditEntry>(limit);
        string? expectedPreviousHash = null;
        var total = 0;
        var lineNumber = 0;

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (total >= MaximumLedgerEntries)
                return Invalid(recent, total, $"Ledger exceeds the {MaximumLedgerEntries} entry safety limit.");

            RecoveryAuditEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize(line, RecoveryAuditJsonContext.Default.RecoveryAuditEntry);
            }
            catch (JsonException ex)
            {
                return Invalid(recent, total, $"Line {lineNumber} is not valid audit JSON: {ex.Message}");
            }

            if (entry is null || entry.FormatVersion != CurrentFormatVersion)
                return Invalid(recent, total, $"Line {lineNumber} has an unsupported recovery audit format.");
            if (!string.Equals(entry.PreviousHash, expectedPreviousHash, StringComparison.OrdinalIgnoreCase))
                return Invalid(recent, total, $"Line {lineNumber} does not link to the preceding audit entry.");

            var expectedHash = ComputeHash(
                entry.FormatVersion,
                entry.EventId,
                entry.AtUtc,
                entry.Actor,
                entry.Action,
                entry.Outcome,
                entry.PlanId,
                entry.BackupFile,
                entry.Sha256,
                entry.Reason,
                entry.Detail,
                entry.PreviousHash);
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(
                        Convert.FromHexString(expectedHash),
                        Convert.FromHexString(entry.EntryHash)))
                    return Invalid(recent, total, $"Line {lineNumber} hash does not match its recorded content.");
            }
            catch (FormatException)
            {
                return Invalid(recent, total, $"Line {lineNumber} contains a malformed audit hash.");
            }

            expectedPreviousHash = entry.EntryHash;
            total++;
            recent.Enqueue(entry);
            if (recent.Count > limit) recent.Dequeue();
        }

        return new RecoveryAuditHistory(recent.Reverse().ToList(), true, null, total);
    }

    private static RecoveryAuditHistory Invalid(
        IEnumerable<RecoveryAuditEntry> recent,
        int total,
        string error) =>
        new(recent.Reverse().ToList(), false, error, total);

    private string LedgerPath() => Path.Combine(
        ReleaseStateBootstrap.ResolveStateRoot(configuration),
        "recovery",
        "recovery-audit.ndjson");

    private static string ComputeHash(
        int formatVersion,
        string eventId,
        DateTimeOffset atUtc,
        string actor,
        string action,
        string outcome,
        string? planId,
        string? backupFile,
        string? sha256,
        string? reason,
        string? detail,
        string? previousHash)
    {
        var canonical = string.Join("\u001f", new[]
        {
            formatVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            eventId,
            atUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            actor,
            action,
            outcome,
            planId ?? string.Empty,
            backupFile ?? string.Empty,
            sha256 ?? string.Empty,
            reason ?? string.Empty,
            detail ?? string.Empty,
            previousHash ?? string.Empty,
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static string Normalize(string? value, string fallback, int maximumLength)
    {
        var normalized = NormalizeOptional(value, maximumLength);
        return string.IsNullOrWhiteSpace(normalized) ? fallback : normalized;
    }

    private static string? NormalizeOptional(string? value, int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (normalized.Length > maximumLength) normalized = normalized[..maximumLength];
        return normalized;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RecoveryAuditEntry))]
[JsonSerializable(typeof(RecoveryAuditHistory))]
internal sealed partial class RecoveryAuditJsonContext : JsonSerializerContext;
