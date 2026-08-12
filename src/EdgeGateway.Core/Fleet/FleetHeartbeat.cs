using System.Security.Cryptography;
using System.Text;

namespace EdgeGateway.Core.Fleet;

public sealed record InventorySummary(int Total, int Healthy, int Degraded, int Offline);
public sealed record StorageHealth(long AvailableBytes, long DatabaseBytes, string Status);
public sealed record SecurityPosture(int TrustedCertificates, int PendingCertificates, int ExpiringCertificates, string Status);
/// <summary>Read-only fleet contract. Deliberately contains no command or control fields.</summary>
public sealed record FleetHeartbeat(string ContractVersion, string GatewayId, string SiteId, string SoftwareVersion,
    int SchemaVersion, DateTimeOffset GeneratedAt, string Health, InventorySummary Adapters,
    InventorySummary Devices, StorageHealth Storage, SecurityPosture Security, string ConfigurationFingerprint);

public static class GatewayIdentity
{
    public static string GetOrCreate(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        var id = Guid.NewGuid().ToString("N");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(id);
        return id;
    }

    public static string ConfigurationFingerprint(string canonicalConfiguration) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalConfiguration)));
}
