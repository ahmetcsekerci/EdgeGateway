using System.Text.Json.Serialization;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Host.Config;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Deployment;

internal sealed record CoordinatedRuntimeActivationJournal(
    int FormatVersion,
    string RequestId,
    string PlanId,
    string PackageId,
    string DatabaseRollbackPath,
    string RuntimeRollbackPath,
    bool RuntimeConfigExisted,
    string Phase,
    DateTimeOffset UpdatedAtUtc);

internal sealed record RuntimeActivationCandidate(RuntimeConfig Raw, RuntimeConfig Effective);

/// <summary>
/// Coordinates the non-SQLite half of a signed configuration activation. A verified
/// DB rollback snapshot and a private runtime-config rollback copy are created before
/// either persistence layer is committed. If the process dies mid-commit, the next
/// startup restores both resources before product workers are allowed to start.
/// </summary>
internal static class CoordinatedRuntimeConfigActivation
{
    private const int CurrentFormatVersion = 1;
    private const string JournalFileName = "configuration-activation-transaction.json";

    public static RuntimeActivationCandidate PrepareCandidate(
        PortableRuntimeSettings target,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(configuration);

        var raw = RuntimeConfigStore.Load();
        var candidate = RuntimeConfigStore.Clone(raw);
        ApplyPortable(candidate, target);
        Validate(candidate);

        var effective = RuntimeConfigStore.ApplyConfiguredOverrides(
            RuntimeConfigStore.Clone(candidate),
            configuration);
        Validate(effective);
        EnsureTargetCompatible(effective, target);
        return new RuntimeActivationCandidate(candidate, effective);
    }

    public static RuntimeConfig CurrentEffective(
        IConfiguration configuration,
        RuntimeConfig? alreadyLoaded)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return alreadyLoaded is null
            ? RuntimeConfigStore.LoadEffective(configuration)
            : RuntimeConfigStore.Clone(alreadyLoaded);
    }

    public static CoordinatedRuntimeActivationJournal Begin(
        IConfiguration configuration,
        string stateRoot,
        ConfigurationActivationRequest request)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateRoot);
        ArgumentNullException.ThrowIfNull(request);

        var packageRoot = Path.Combine(stateRoot, "configuration-packages");
        var rollbackRoot = Path.Combine(stateRoot, "backups");
        Directory.CreateDirectory(packageRoot);
        Directory.CreateDirectory(rollbackRoot);

        var databaseRollback = Path.Combine(rollbackRoot, $"configtx_rollback_{request.RequestId}.db");
        DeleteDatabaseArtifact(databaseRollback);
        CreateDatabaseSnapshot(PendingRestoreBootstrap.ResolveDatabasePath(configuration), databaseRollback);
        BackupArtifactIntegrity.CreateMetadataAsync(databaseRollback, ReleaseCatalog.Current)
            .GetAwaiter().GetResult();

        var runtimePath = RuntimeConfigStore.ResolvePath();
        var runtimeRollback = Path.Combine(packageRoot, $"runtime-rollback-{request.RequestId}.json");
        if (File.Exists(runtimeRollback)) File.Delete(runtimeRollback);
        var runtimeExisted = File.Exists(runtimePath);
        if (runtimeExisted)
        {
            File.Copy(runtimePath, runtimeRollback, overwrite: true);
            RestrictPrivateFile(runtimeRollback);
        }

        var journal = new CoordinatedRuntimeActivationJournal(
            CurrentFormatVersion,
            request.RequestId,
            request.PlanId,
            request.PackageId,
            databaseRollback,
            runtimeRollback,
            runtimeExisted,
            "Committing",
            DateTimeOffset.UtcNow);
        BackupArtifactIntegrity.WriteJsonAtomicallyAsync(JournalPath(stateRoot), journal)
            .GetAwaiter().GetResult();
        return journal;
    }

    public static void CommitRuntime(
        IConfiguration configuration,
        RuntimeActivationCandidate candidate,
        RuntimeConfig? loadedRuntimeConfig)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(candidate);

        RuntimeConfigStore.Save(candidate.Raw);
        var persistedEffective = RuntimeConfigStore.LoadEffective(configuration);
        EnsureEquivalent(candidate.Effective, persistedEffective);
        if (loadedRuntimeConfig is not null)
            RuntimeConfigStore.CopyFrom(loadedRuntimeConfig, persistedEffective);
    }

    public static void Complete(string stateRoot, CoordinatedRuntimeActivationJournal journal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stateRoot);
        ArgumentNullException.ThrowIfNull(journal);
        DeleteDatabaseArtifact(journal.DatabaseRollbackPath);
        TryDelete(journal.RuntimeRollbackPath);
        TryDelete(JournalPath(stateRoot));
    }

    public static string? RollbackAfterFailure(
        IConfiguration configuration,
        string stateRoot,
        CoordinatedRuntimeActivationJournal? journal,
        RuntimeConfig? loadedRuntimeConfig)
    {
        if (journal is null) return null;
        try
        {
            Restore(configuration, stateRoot, journal, loadedRuntimeConfig);
            return null;
        }
        catch (Exception rollbackError)
        {
            return $"Coordinated rollback also failed: {rollbackError.Message}";
        }
    }

    /// <summary>
    /// Called before a new activation is processed. Presence of the journal means the
    /// previous process may have died between DB and config commits. Fail closed by
    /// restoring the known pre-activation state even if the DB swap had not happened.
    /// </summary>
    public static CoordinatedRuntimeActivationJournal? RecoverInterrupted(
        IConfiguration configuration,
        string stateRoot,
        RuntimeConfig? loadedRuntimeConfig)
    {
        var path = JournalPath(stateRoot);
        if (!File.Exists(path)) return null;

        using var stream = File.OpenRead(path);
        var journal = System.Text.Json.JsonSerializer.Deserialize(
            stream,
            CoordinatedRuntimeActivationJsonContext.Default.CoordinatedRuntimeActivationJournal)
            ?? throw new InvalidDataException("Configuration activation transaction journal is empty.");
        if (journal.FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException($"Unsupported configuration activation transaction format {journal.FormatVersion}.");

        Restore(configuration, stateRoot, journal, loadedRuntimeConfig);
        return journal;
    }

    private static void Restore(
        IConfiguration configuration,
        string stateRoot,
        CoordinatedRuntimeActivationJournal journal,
        RuntimeConfig? loadedRuntimeConfig)
    {
        var validation = BackupArtifactIntegrity.ValidateAsync(journal.DatabaseRollbackPath)
            .GetAwaiter().GetResult();
        if (!validation.IsValid)
            throw new InvalidDataException($"Coordinated rollback database is invalid: {validation.Error}");

        PendingRestoreBootstrap.QueueAsync(journal.DatabaseRollbackPath, stateRoot)
            .GetAwaiter().GetResult();
        var restored = PendingRestoreBootstrap.ApplyIfPending(
            configuration,
            stateRoot,
            Path.Combine(stateRoot, "backups"));
        if (restored is null)
            throw new InvalidOperationException("Coordinated database rollback did not execute.");

        var runtimePath = RuntimeConfigStore.ResolvePath();
        if (journal.RuntimeConfigExisted)
        {
            if (!File.Exists(journal.RuntimeRollbackPath))
                throw new FileNotFoundException("Runtime configuration rollback copy is missing.", journal.RuntimeRollbackPath);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(runtimePath))!);
            var temp = runtimePath + ".rollback.tmp";
            try
            {
                File.Copy(journal.RuntimeRollbackPath, temp, overwrite: true);
                File.Move(temp, runtimePath, overwrite: true);
            }
            finally
            {
                TryDelete(temp);
            }
        }
        else
        {
            TryDelete(runtimePath);
        }

        if (loadedRuntimeConfig is not null)
            RuntimeConfigStore.CopyFrom(loadedRuntimeConfig, RuntimeConfigStore.LoadEffective(configuration));

        DeleteDatabaseArtifact(journal.DatabaseRollbackPath);
        TryDelete(journal.RuntimeRollbackPath);
        TryDelete(JournalPath(stateRoot));
    }

    private static void ApplyPortable(RuntimeConfig candidate, PortableRuntimeSettings target)
    {
        candidate.Deadband = target.Deadband;
        candidate.MqttHost = target.MqttHost;
        candidate.MqttPort = target.MqttPort;
        candidate.MqttTopic = target.MqttTopic;
        candidate.MqttClientId = target.MqttClientId;
        candidate.MqttUsername = target.MqttUsername;
        candidate.PurgeCheckInterval = target.PurgeCheckInterval;
        candidate.PurgeDiskPath = target.PurgeDiskPath;
        candidate.PurgeMaxAgeDays = target.PurgeMaxAgeDays;
        candidate.ModbusHost = target.ModbusHost;
        candidate.ModbusPort = target.ModbusPort;
        candidate.ModbusUnitId = target.ModbusUnitId;
        candidate.ModbusPollIntervalMs = target.ModbusPollIntervalMs;
        candidate.ModbusEnabled = target.ModbusEnabled;
        candidate.OpcUaEndpoint = target.OpcUaEndpoint;
        candidate.OpcUaSecurityPolicy = target.OpcUaSecurityPolicy;
        candidate.OpcUaAuthMode = target.OpcUaAuthMode;
        candidate.EnableWorkOrderApproval = target.EnableWorkOrderApproval;
        candidate.ApprovalStructure = target.ApprovalStructure;
        candidate.ApprovalRoles = target.ApprovalRoles;

        if (target.RequiresMqttPassword && string.IsNullOrEmpty(candidate.MqttPassword))
            throw new InvalidOperationException(
                "Signed runtime configuration requires an MQTT password that is not provisioned on this target.");
    }

    private static void Validate(RuntimeConfig config)
    {
        if (!double.IsFinite(config.Deadband) || config.Deadband < 0)
            throw new InvalidDataException("Runtime deadband must be a finite non-negative value.");
        if (string.IsNullOrWhiteSpace(config.MqttHost))
            throw new InvalidDataException("Runtime MQTT host is required.");
        if (config.MqttPort is < 1 or > 65535)
            throw new InvalidDataException("Runtime MQTT port must be between 1 and 65535.");
        if (string.IsNullOrWhiteSpace(config.MqttTopic))
            throw new InvalidDataException("Runtime MQTT topic is required.");
        if (!TimeSpan.TryParse(config.PurgeCheckInterval, out var purgeInterval) || purgeInterval <= TimeSpan.Zero)
            throw new InvalidDataException("Runtime purge interval must be a positive TimeSpan.");
        if (string.IsNullOrWhiteSpace(config.PurgeDiskPath))
            throw new InvalidDataException("Runtime purge disk path is required.");
        if (config.PurgeMaxAgeDays < 1)
            throw new InvalidDataException("Runtime purge max age must be at least one day.");
        if (string.IsNullOrWhiteSpace(config.ModbusHost))
            throw new InvalidDataException("Runtime Modbus host is required.");
        if (config.ModbusPort is < 1 or > 65535)
            throw new InvalidDataException("Runtime Modbus port must be between 1 and 65535.");
        if (config.ModbusUnitId is < 0 or > 255)
            throw new InvalidDataException("Runtime Modbus unit ID must be between 0 and 255.");
        if (config.ModbusPollIntervalMs < 50)
            throw new InvalidDataException("Runtime Modbus polling interval must be at least 50 ms.");
        if (string.IsNullOrWhiteSpace(config.OpcUaEndpoint)
            || !Uri.TryCreate(config.OpcUaEndpoint, UriKind.Absolute, out _))
            throw new InvalidDataException("Runtime OPC UA endpoint must be an absolute URI.");
        if (config.OpcUaAuthMode is not ("Anonymous" or "User" or "Certificate"))
            throw new InvalidDataException("Runtime OPC UA auth mode is invalid.");
        if (config.ApprovalStructure is not ("RoleBased" or "ManagerBased"))
            throw new InvalidDataException("Runtime approval structure is invalid.");
    }

    private static void EnsureTargetCompatible(RuntimeConfig effective, PortableRuntimeSettings target)
    {
        var actual = Portable(effective);
        if (!string.Equals(
                System.Text.Json.JsonSerializer.Serialize(actual),
                System.Text.Json.JsonSerializer.Serialize(target),
                StringComparison.Ordinal))
            throw new InvalidOperationException(
                "Target-side environment overrides prevent the signed runtime configuration from becoming effective. " +
                "Align MQTT/Modbus/OPC UA overrides or export a package that matches the target environment.");
    }

    private static void EnsureEquivalent(RuntimeConfig expected, RuntimeConfig actual)
    {
        var expectedJson = System.Text.Json.JsonSerializer.Serialize(expected);
        var actualJson = System.Text.Json.JsonSerializer.Serialize(actual);
        if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            throw new InvalidDataException("Persisted runtime configuration does not match the validated activation candidate.");
    }

    private static PortableRuntimeSettings Portable(RuntimeConfig config) => new()
    {
        Deadband = config.Deadband,
        MqttHost = config.MqttHost,
        MqttPort = config.MqttPort,
        MqttTopic = config.MqttTopic,
        MqttClientId = config.MqttClientId,
        MqttUsername = config.MqttUsername,
        RequiresMqttPassword = !string.IsNullOrEmpty(config.MqttPassword),
        PurgeCheckInterval = config.PurgeCheckInterval,
        PurgeDiskPath = config.PurgeDiskPath,
        PurgeMaxAgeDays = config.PurgeMaxAgeDays,
        ModbusHost = config.ModbusHost,
        ModbusPort = config.ModbusPort,
        ModbusUnitId = config.ModbusUnitId,
        ModbusPollIntervalMs = config.ModbusPollIntervalMs,
        ModbusEnabled = config.ModbusEnabled,
        OpcUaEndpoint = config.OpcUaEndpoint,
        OpcUaSecurityPolicy = config.OpcUaSecurityPolicy,
        OpcUaAuthMode = config.OpcUaAuthMode,
        EnableWorkOrderApproval = config.EnableWorkOrderApproval,
        ApprovalStructure = config.ApprovalStructure,
        ApprovalRoles = config.ApprovalRoles,
    };

    private static void CreateDatabaseSnapshot(string source, string destination)
    {
        if (!File.Exists(source))
            throw new FileNotFoundException("Live database does not exist.", source);
        var cs = new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"VACUUM INTO '{destination.Replace("'", "''", StringComparison.Ordinal)}';";
        command.ExecuteNonQuery();
    }

    private static string JournalPath(string stateRoot) =>
        Path.Combine(stateRoot, "configuration-packages", JournalFileName);

    private static void DeleteDatabaseArtifact(string path)
    {
        TryDelete(path);
        TryDelete(BackupArtifactIntegrity.MetadataPath(path));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void RestrictPrivateFile(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CoordinatedRuntimeActivationJournal))]
internal sealed partial class CoordinatedRuntimeActivationJsonContext : JsonSerializerContext;
