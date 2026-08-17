using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Host.Deployment;

public sealed record HaRestoreReplicaPublication(
    long Epoch,
    long Generation,
    string SnapshotName,
    string Sha256);

/// <summary>
/// Publishes an operator-approved database restore as the authoritative HA replica
/// before the normal leadership service starts. Without this hand-off a restarted
/// member can briefly be passive (the previous lease owner token is still valid) and
/// immediately re-apply the newer pre-restore replica over the operator's restore.
/// </summary>
public static class HaRestoreReplicaBootstrap
{
    private const string LeaseName = "gateway-active";
    private const string ManifestFileName = "replication.manifest";

    public static HaRestoreReplicaPublication? PublishIfEnabled(
        IConfiguration configuration,
        string restoredDatabasePath)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(restoredDatabasePath);

        if (!configuration.GetValue<bool>("Ha:Enabled")
            || !(configuration.GetValue<bool?>("Ha:ReplicateDatabase") ?? true))
        {
            return null;
        }

        if (!File.Exists(restoredDatabasePath))
            throw new FileNotFoundException("Restored database does not exist.", restoredDatabasePath);

        var replicationPath = ResolvePath(
            configuration["Ha:ReplicationPath"],
            Path.Combine(GatewayPaths.DataRoot, "ha", "replication"));
        var coordinationPath = ResolvePath(
            configuration["Ha:CoordinationPath"],
            Path.Combine(GatewayPaths.DataRoot, "ha", "coordination.db"));

        Directory.CreateDirectory(replicationPath);

        var epoch = checked(Math.Max(
            ReadLeaseEpoch(coordinationPath),
            ReadManifestEpoch(Path.Combine(replicationPath, ManifestFileName))) + 1);
        const long generation = 1;
        var snapshotName = $"edgegateway-replica-{epoch}-{generation}.db";
        var snapshotPath = Path.Combine(replicationPath, snapshotName);
        var tempPath = Path.Combine(
            replicationPath,
            $".{snapshotName}.operator-restore.{Guid.NewGuid():N}.tmp");

        try
        {
            File.Copy(restoredDatabasePath, tempPath, overwrite: false);
            BackupArtifactIntegrity.EnsureSqliteHealthyAsync(tempPath).GetAwaiter().GetResult();
            var sha256 = BackupArtifactIntegrity.ComputeSha256Async(tempPath).GetAwaiter().GetResult();
            var bytes = new FileInfo(tempPath).Length;

            File.Move(tempPath, snapshotPath, overwrite: true);

            var instanceId = configuration["Ha:InstanceId"]?.Trim();
            if (string.IsNullOrWhiteSpace(instanceId)) instanceId = "operator-restore";
            var ownerToken = $"operator-restore-{Guid.NewGuid():N}";
            var manifest = string.Join(
                "|",
                epoch.ToString(CultureInfo.InvariantCulture),
                generation.ToString(CultureInfo.InvariantCulture),
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                instanceId,
                ownerToken,
                bytes.ToString(CultureInfo.InvariantCulture),
                snapshotName,
                sha256,
                string.Empty,
                string.Empty);

            WriteTextAtomically(Path.Combine(replicationPath, ManifestFileName), manifest);
            CleanupOldDatabaseReplicas(replicationPath, snapshotName);

            return new HaRestoreReplicaPublication(epoch, generation, snapshotName, sha256);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static long ReadLeaseEpoch(string coordinationPath)
    {
        if (!File.Exists(coordinationPath)) return 0;
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = coordinationPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT epoch FROM ha_leases WHERE lease_name = $name LIMIT 1;";
            command.Parameters.AddWithValue("$name", LeaseName);
            var value = command.ExecuteScalar();
            return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            // The manifest is independently epoch-fenced. A missing/legacy/locked
            // coordinator must not make a verified local restore impossible.
            return 0;
        }
    }

    private static long ReadManifestEpoch(string manifestPath)
    {
        if (!File.Exists(manifestPath)) return 0;
        try
        {
            var parts = File.ReadAllText(manifestPath).Split('|');
            return parts.Length > 0
                   && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch)
                ? epoch
                : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private static string ResolvePath(string? configured, string fallback) =>
        Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim());

    private static void WriteTextAtomically(string path, string content)
    {
        var tempPath = path + ".restore.tmp";
        try
        {
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private static void CleanupOldDatabaseReplicas(string replicationPath, string keepName)
    {
        foreach (var path in Directory.EnumerateFiles(replicationPath, "edgegateway-replica-*.db"))
        {
            if (!string.Equals(Path.GetFileName(path), keepName, StringComparison.Ordinal))
                TryDelete(path);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup only. The committed manifest never references the
            // temporary/old file, so a cleanup failure cannot change restore state.
        }
    }
}
