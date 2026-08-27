using System.Text.Json;
using System.Text.Json.Serialization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Deployment;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Config;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Deployment;

public sealed class ConfigurationActivationQueueRequest
{
    public string PlanId { get; set; } = string.Empty;
}

public sealed record ConfigurationActivationRequest(
    int FormatVersion,
    string RequestId,
    string PlanId,
    string PackageId,
    string PackageSha256,
    string BaselineSemanticSha256,
    string Actor,
    string Reason,
    DateTimeOffset QueuedAtUtc);

public sealed record ConfigurationActivationResult(
    int FormatVersion,
    string RequestId,
    string PlanId,
    string PackageId,
    bool Succeeded,
    string? CandidateBackup,
    string? CandidateSha256,
    string? RollbackBackup,
    string? Error,
    DateTimeOffset CompletedAtUtc);

public sealed record ConfigurationActivationStatus(
    string Phase,
    ConfigurationActivationRequest? Pending,
    ConfigurationActivationResult? LastResult,
    string? Detail);

/// <summary>
/// Queues only an immutable activation intent. The candidate database and runtime
/// configuration are deliberately NOT built while the gateway is running because that
/// would snapshot historian/maintenance state too early. Candidate construction happens
/// at the next process start before product workers open SQLite.
/// </summary>
public sealed class ConfigurationActivationCoordinator(
    ConfigurationApplyPlanner planner,
    IConfiguration configuration,
    TimeProvider timeProvider)
{
    public const int CurrentFormatVersion = 1;
    private const string RequestFileName = "configuration-activation-request.json";
    private const string ResultFileName = "configuration-activation-result.json";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<ConfigurationActivationRequest> QueueAsync(
        string planId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(planId)) throw new ArgumentException("Apply plan ID is required.", nameof(planId));
        if (string.IsNullOrWhiteSpace(actor)) throw new ArgumentException("Authenticated actor is required.", nameof(actor));

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(RequestPath()))
                throw new InvalidOperationException("A configuration activation is already queued and awaiting restart.");
            if (File.Exists(Path.Combine(StateRoot(), PendingRestoreBootstrap.MarkerFileName)))
                throw new InvalidOperationException("A database recovery is already queued. Complete or cancel recovery before configuration activation.");

            var plan = await planner.GetPlanAsync(cancellationToken)
                ?? throw new InvalidOperationException("No configuration apply plan exists.");
            if (!string.Equals(plan.PlanId, planId.Trim(), StringComparison.Ordinal))
                throw new InvalidOperationException("Apply plan ID does not match the current plan.");
            if (!string.Equals(plan.State, ConfigurationApplyPlanStates.Planned, StringComparison.Ordinal))
                throw new InvalidOperationException($"Apply plan is in '{plan.State}' state. Generate a fresh plan before queueing activation.");

            EnsureSupported(plan);
            if (plan.TotalChanges == 0)
                throw new InvalidOperationException("Apply plan has no semantic configuration changes.");

            var package = await planner.LoadPlannedPackageAsync(plan, cancellationToken);
            var currentHash = await planner.CaptureCurrentSemanticHashAsync(package, cancellationToken);
            if (!string.Equals(currentHash, plan.CurrentConfigurationSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Live configuration changed after planning. Generate a new apply plan before activation.");

            var request = new ConfigurationActivationRequest(
                CurrentFormatVersion,
                Guid.NewGuid().ToString("N"),
                plan.PlanId,
                plan.PackageId,
                plan.PackageSha256,
                plan.CurrentConfigurationSha256,
                actor.Trim(),
                plan.Reason,
                timeProvider.GetUtcNow());

            await planner.SavePlanStateAsync(plan, ConfigurationApplyPlanStates.ActivationQueued, cancellationToken);
            try
            {
                await BackupArtifactIntegrity.WriteJsonAtomicallyAsync(RequestPath(), request, cancellationToken);
            }
            catch
            {
                try
                {
                    await planner.SavePlanStateAsync(
                        plan with { State = ConfigurationApplyPlanStates.ActivationQueued },
                        ConfigurationApplyPlanStates.Planned,
                        cancellationToken);
                }
                catch { }
                throw;
            }
            return request;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ConfigurationActivationStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var pending = await ReadAsync(
            RequestPath(),
            ConfigurationActivationJsonContext.Default.ConfigurationActivationRequest,
            cancellationToken);
        var result = await ReadAsync(
            ResultPath(),
            ConfigurationActivationJsonContext.Default.ConfigurationActivationResult,
            cancellationToken);

        return pending is not null
            ? new ConfigurationActivationStatus(
                "ActivationQueued",
                pending,
                result,
                "Activation is immutable and restart-bound. Database, runtime-config, Published SCADA and retirement candidates are validated before becoming authoritative.")
            : result is not null
                ? new ConfigurationActivationStatus(
                    result.Succeeded ? "Activated" : "ActivationFailed",
                    null,
                    result,
                    result.Succeeded
                        ? "The signed package was applied through coordinated startup activation. Removed identities were retired instead of hard-deleted, SCADA changes were published as local target revisions, and a verified pre-activation rollback backup is available."
                        : "Startup activation failed or was recovered fail-closed; the pre-activation configuration was restored when commit had begun.")
                : new ConfigurationActivationStatus("Idle", null, null, "No configuration activation is queued.");
    }

    internal static void EnsureSupported(ConfigurationApplyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var supported = new HashSet<string>(StringComparer.Ordinal)
        {
            "Connections", "Tags", "Data routes", "Sites", "Assets", "Devices",
            "Asset templates", "Layouts", "SCADA engineering", "Alarm rules", "Runtime settings",
        };
        var unknown = plan.Domains.Where(x => !supported.Contains(x.Domain)).Select(x => x.Domain).Distinct().ToList();
        if (unknown.Count > 0)
            throw new InvalidOperationException(
                "Configuration plan contains unsupported domains: " + string.Join(", ", unknown) + ".");
    }

    private string StateRoot() => ReleaseStateBootstrap.ResolveStateRoot(configuration);
    private string RequestPath() => Path.Combine(StateRoot(), "configuration-packages", RequestFileName);
    private string ResultPath() => Path.Combine(StateRoot(), "configuration-packages", ResultFileName);

    private static async Task<T?> ReadAsync<T>(
        string path,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return default;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken);
    }
}

/// <summary>
/// Executes a queued signed configuration deployment before runtime services open the
/// database. It clones the latest live DB, prepares target runtime and SCADA revisions,
/// converts omissions into auditable retirement state, proves the coordinated candidate
/// matches the signed active target semantically, then commits persistence layers behind
/// a crash-recoverable transaction journal.
/// </summary>
public static class PendingConfigurationActivationBootstrap
{
    private const int CurrentFormatVersion = 1;
    private const string RequestFileName = "configuration-activation-request.json";
    private const string ResultFileName = "configuration-activation-result.json";
    private const string PlanFileName = "configuration-apply-plan.json";

    public static ConfigurationActivationResult? ApplyIfPending(
        IConfiguration configuration,
        RuntimeConfig? loadedRuntimeConfig = null)
    {
        var root = ReleaseStateBootstrap.ResolveStateRoot(configuration);
        var packageRoot = Path.Combine(root, "configuration-packages");
        var requestPath = Path.Combine(packageRoot, RequestFileName);

        var interrupted = CoordinatedRuntimeConfigActivation.RecoverInterrupted(
            configuration,
            root,
            loadedRuntimeConfig);
        if (interrupted is not null)
        {
            var recovered = new ConfigurationActivationResult(
                CurrentFormatVersion,
                interrupted.RequestId,
                interrupted.PlanId,
                interrupted.PackageId,
                false,
                null,
                null,
                Path.GetFileName(interrupted.DatabaseRollbackPath),
                "A previous coordinated configuration activation was interrupted. Pre-activation database and runtime configuration were restored before startup.",
                DateTimeOffset.UtcNow);
            Directory.CreateDirectory(packageRoot);
            WriteResult(packageRoot, recovered);
            TryMarkPlanFailed(Path.Combine(packageRoot, PlanFileName));
            try { File.Delete(requestPath); } catch { }
            return recovered;
        }

        if (!File.Exists(requestPath)) return null;

        ConfigurationActivationRequest? request = null;
        string? candidatePath = null;
        CoordinatedRuntimeActivationJournal? transaction = null;
        try
        {
            request = ReadRequired(
                requestPath,
                ConfigurationActivationJsonContext.Default.ConfigurationActivationRequest);
            if (request.FormatVersion != CurrentFormatVersion)
                throw new InvalidDataException($"Unsupported configuration activation request format {request.FormatVersion}.");

            var planPath = Path.Combine(packageRoot, PlanFileName);
            var plan = ReadRequired(planPath, ConfigurationApplyJsonContext.Default.ConfigurationApplyPlan);
            if (!string.Equals(plan.PlanId, request.PlanId, StringComparison.Ordinal)
                || !string.Equals(plan.PackageId, request.PackageId, StringComparison.Ordinal)
                || !string.Equals(plan.PackageSha256, request.PackageSha256, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(plan.CurrentConfigurationSha256, request.BaselineSemanticSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Activation request no longer matches its immutable apply plan.");
            if (!string.Equals(plan.State, ConfigurationApplyPlanStates.ActivationQueued, StringComparison.Ordinal))
                throw new InvalidDataException($"Configuration apply plan is in unexpected state '{plan.State}'.");
            ConfigurationActivationCoordinator.EnsureSupported(plan);

            var package = LoadAndVerifyPackage(configuration, request, root);
            var document = JsonSerializer.Deserialize(
                package.ConfigurationJson,
                ConfigurationPackageJsonContext.Default.PortableConfigurationDocument)
                ?? throw new InvalidDataException("Signed configuration payload is empty.");
            var structuralErrors = PortableConfigurationPolicy.Validate(document);
            if (structuralErrors.Count > 0)
                throw new InvalidDataException("Signed configuration payload is invalid: " + string.Join(" ", structuralErrors));

            var livePath = PendingRestoreBootstrap.ResolveDatabasePath(configuration);
            var liveFactory = Factory(livePath);
            var runtime = CoordinatedRuntimeConfigActivation.CurrentEffective(configuration, loadedRuntimeConfig);
            var runtimeCandidate = CoordinatedRuntimeConfigActivation.PrepareCandidate(document.Runtime, configuration);

            var liveDocument = Capture(liveFactory, runtime, request.PackageId);
            var liveHash = ConfigurationChangeSetBuilder.ComputeSemanticHash(
                ConfigurationSemanticNormalizer.Normalize(JsonSerializer.Serialize(
                    liveDocument,
                    ConfigurationPackageJsonContext.Default.PortableConfigurationDocument)));
            if (!string.Equals(liveHash, request.BaselineSemanticSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Live configuration changed after activation was queued. Candidate activation was cancelled without changing persistent configuration.");

            var backups = Path.Combine(root, "backups");
            Directory.CreateDirectory(backups);
            candidatePath = Path.Combine(backups, $"configcandidate_{request.RequestId}.db");
            DeleteArtifacts(candidatePath);
            VacuumInto(liveFactory, candidatePath);

            var candidateFactory = Factory(candidatePath);
            ConfigurationRetirementDeployment.ReactivateTargetIdentities(candidateFactory, document);
            ApplySupportedDocument(
                candidateFactory,
                document,
                request.Actor,
                $"Signed package {request.PackageId}; plan {request.PlanId}; {request.Reason}");
            ConfigurationRetirementDeployment.ApplyRemovals(
                candidateFactory,
                plan,
                request.Actor,
                request.Reason,
                request.PackageId);
            BackupArtifactIntegrity.EnsureSqliteHealthyAsync(candidatePath).GetAwaiter().GetResult();

            var candidateDocument = Capture(candidateFactory, runtimeCandidate.Effective, request.PackageId);
            var candidateSemantic = ConfigurationChangeSetBuilder.ComputeSemanticHash(
                ConfigurationSemanticNormalizer.Normalize(JsonSerializer.Serialize(
                    candidateDocument,
                    ConfigurationPackageJsonContext.Default.PortableConfigurationDocument)));
            var targetSemantic = ConfigurationChangeSetBuilder.ComputeSemanticHash(
                ConfigurationSemanticNormalizer.Normalize(package.ConfigurationJson));
            if (!string.Equals(candidateSemantic, targetSemantic, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Prepared database/runtime/SCADA/retirement candidate does not semantically match the signed configuration package.");

            var candidateMetadata = BackupArtifactIntegrity.CreateMetadataAsync(
                candidatePath,
                ReleaseCatalog.Current).GetAwaiter().GetResult();

            // From this point forward a power loss may leave one persistence layer
            // committed and the other untouched. The durable journal owns recovery.
            transaction = CoordinatedRuntimeConfigActivation.Begin(configuration, root, request);

            PendingRestoreBootstrap.QueueAsync(candidatePath, root).GetAwaiter().GetResult();
            var restore = PendingRestoreBootstrap.ApplyIfPending(configuration, root, backups)
                ?? throw new InvalidOperationException("Configuration candidate restore did not execute.");

            CoordinatedRuntimeConfigActivation.CommitRuntime(
                configuration,
                runtimeCandidate,
                loadedRuntimeConfig);

            var result = new ConfigurationActivationResult(
                CurrentFormatVersion,
                request.RequestId,
                request.PlanId,
                request.PackageId,
                true,
                Path.GetFileName(candidatePath),
                candidateMetadata.Sha256,
                restore.RollbackBackup,
                null,
                DateTimeOffset.UtcNow);
            WriteResult(packageRoot, result);
            WritePlanState(planPath, plan, ConfigurationApplyPlanStates.Activated);
            File.Delete(requestPath);
            CoordinatedRuntimeConfigActivation.Complete(root, transaction);
            return result;
        }
        catch (Exception ex)
        {
            var rollbackError = CoordinatedRuntimeConfigActivation.RollbackAfterFailure(
                configuration,
                root,
                transaction,
                loadedRuntimeConfig);
            if (candidatePath is not null) DeleteArtifacts(candidatePath);
            var error = rollbackError is null ? ex.Message : $"{ex.Message} {rollbackError}";
            var failed = new ConfigurationActivationResult(
                CurrentFormatVersion,
                request?.RequestId ?? "unknown",
                request?.PlanId ?? "unknown",
                request?.PackageId ?? "unknown",
                false,
                null,
                null,
                transaction is null ? null : Path.GetFileName(transaction.DatabaseRollbackPath),
                error,
                DateTimeOffset.UtcNow);
            Directory.CreateDirectory(packageRoot);
            WriteResult(packageRoot, failed);
            TryMarkPlanFailed(Path.Combine(packageRoot, PlanFileName));
            try { File.Delete(requestPath); } catch { }
            return failed;
        }
    }

    private static ConfigurationPackage LoadAndVerifyPackage(
        IConfiguration configuration,
        ConfigurationActivationRequest request,
        string root)
    {
        var stagedDirectory = configuration["Deployment:ConfigurationPackages:StagingDirectory"];
        stagedDirectory = string.IsNullOrWhiteSpace(stagedDirectory)
            ? Path.Combine(root, "configuration-packages", "staged")
            : Path.GetFullPath(stagedDirectory);
        var packagePath = Path.Combine(stagedDirectory, request.PackageId + ".edgecfg.json");
        var package = ReadRequired(
            packagePath,
            ConfigurationPackageJsonContext.Default.ConfigurationPackage);
        if (!string.Equals(package.PackageId, request.PackageId, StringComparison.Ordinal)
            || !string.Equals(package.ConfigurationSha256, request.PackageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Staged package identity changed after activation was queued.");

        var trust = new ConfigurationPackageTrustStore(
            configuration,
            NullLogger<ConfigurationPackageTrustStore>.Instance);
        var liveFactory = Factory(PendingRestoreBootstrap.ResolveDatabasePath(configuration));
        var gatewayId = configuration["Deployment:ConfigurationPackages:GatewayId"]?.Trim();
        if (string.IsNullOrWhiteSpace(gatewayId)) gatewayId = "edgegateway";
        var siteId = configuration["Deployment:ConfigurationPackages:SiteId"]?.Trim();
        if (string.IsNullOrWhiteSpace(siteId))
        {
            var retirements = new ConfigurationRetirementStore(liveFactory);
            var retiredSites = retirements.RetiredIds(ConfigurationRetirementDomains.Sites);
            var sites = new SqliteIndustrialAssetRepository(liveFactory).ListSitesAsync().GetAwaiter().GetResult()
                .Where(x => !retiredSites.Contains(x.Id))
                .ToList();
            siteId = sites.Count == 1 ? sites[0].Id : "default-site";
        }

        var envelope = ConfigurationPackagePolicy.Preflight(
            package,
            trust,
            gatewayId,
            siteId,
            new Version(ReleaseCatalog.Current.ProductMajor, ReleaseCatalog.Current.ProductMinor),
            ReleaseCatalog.Current.SchemaVersion);
        if (!envelope.Accepted)
            throw new InvalidDataException("Signed package envelope failed startup verification: " + string.Join(" ", envelope.Errors));
        return package;
    }

    private static void ApplySupportedDocument(
        ISqliteConnectionFactory factory,
        PortableConfigurationDocument document,
        string actor,
        string summary)
    {
        var adapters = new SqliteAdapterInstanceRepository(factory);
        var tags = new SqliteTagRepository(factory);
        var routes = new SqliteDataRouteRepository(factory);
        var assets = new SqliteIndustrialAssetRepository(factory);
        var layouts = new SqliteScadaLayoutRepository(factory);
        var alarms = new SqliteScadaAlarmRepository(factory);

        foreach (var connection in document.Connections.OrderBy(x => x.Id, StringComparer.Ordinal))
            adapters.UpsertAsync(connection).GetAwaiter().GetResult();

        foreach (var site in document.Sites.OrderBy(x => x.Id, StringComparer.Ordinal))
            assets.SaveSiteAsync(site).GetAwaiter().GetResult();

        foreach (var template in document.AssetTemplates.OrderBy(x => x.Id, StringComparer.Ordinal))
            EnsureSaved("asset template", template.Id, assets.SaveTemplateAsync(template).GetAwaiter().GetResult());

        foreach (var asset in TopologicalAssets(document.Assets))
            EnsureSaved("asset", asset.Id, assets.SaveAssetAsync(asset).GetAwaiter().GetResult());

        foreach (var device in document.Devices.OrderBy(x => x.Id, StringComparer.Ordinal))
            EnsureSaved("device", device.Id, assets.SaveDeviceAsync(device).GetAwaiter().GetResult());

        foreach (var tag in document.Tags.OrderBy(x => x.TagId, StringComparer.Ordinal))
        {
            var existing = tags.GetByTagIdAsync(tag.TagId).GetAwaiter().GetResult();
            if (existing is null)
            {
                tags.AddAsync(tag).GetAwaiter().GetResult();
            }
            else
            {
                tag.Id = existing.Id;
                if (!tags.UpdateAsync(tag).GetAwaiter().GetResult())
                    throw new InvalidOperationException($"Tag '{tag.TagId}' could not be updated in the activation candidate.");
            }
        }

        foreach (var portableRoute in document.DataRoutes.OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var existing = routes.GetAsync(portableRoute.Id).GetAwaiter().GetResult();
            if (portableRoute.RequiresPassword && string.IsNullOrEmpty(existing?.Password) && portableRoute.Enabled)
                throw new InvalidOperationException($"Data route '{portableRoute.Id}' requires a target-side password before activation.");
            if (portableRoute.RequiresClientCertificatePassword && string.IsNullOrEmpty(existing?.ClientCertificatePassword) && portableRoute.Enabled)
                throw new InvalidOperationException($"Data route '{portableRoute.Id}' requires a target-side client certificate password before activation.");
            routes.UpsertAsync(portableRoute.ToRuntime(existing?.Password, existing?.ClientCertificatePassword)).GetAwaiter().GetResult();
        }

        // R3D: source revisions are never copied. Desired Published content becomes a
        // new target-local Draft → Validated → Published revision on the candidate DB.
        ScadaConfigurationDeployment.ApplyPublished(factory, document.ScadaEngineering, actor, summary);

        foreach (var layout in document.Layouts.OrderBy(x => x.Id, StringComparer.Ordinal))
            layouts.SaveAsync(layout).GetAwaiter().GetResult();

        foreach (var rule in document.AlarmRules.OrderBy(x => x.Id, StringComparer.Ordinal))
            alarms.SaveRuleAsync(rule).GetAwaiter().GetResult();
    }

    private static PortableConfigurationDocument Capture(
        ISqliteConnectionFactory factory,
        RuntimeConfig runtime,
        string packageId)
    {
        var adapters = new SqliteAdapterInstanceRepository(factory);
        var tags = new SqliteTagRepository(factory);
        var routes = new SqliteDataRouteRepository(factory);
        var assets = new SqliteIndustrialAssetRepository(factory);
        var layouts = new SqliteScadaLayoutRepository(factory);
        var scada = new SqliteScadaEngineeringRepository(factory);
        var alarms = new SqliteScadaAlarmRepository(factory);

        var scadaPackage = scada.ExportAsync().GetAwaiter().GetResult();
        SortScada(scadaPackage);
        var document = new PortableConfigurationDocument
        {
            ExportedAtUtc = DateTimeOffset.UtcNow,
            SourceGatewayId = "activation-candidate",
            SourceSiteId = "activation-candidate",
            SiteProfile = packageId,
            Connections = adapters.GetAllAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Tags = tags.GetAllAsync().GetAwaiter().GetResult().OrderBy(x => x.TagId, StringComparer.Ordinal).ToList(),
            DataRoutes = routes.ListAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).Select(PortableDataRoute.FromRuntime).ToList(),
            Sites = assets.ListSitesAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Assets = assets.ListAssetsAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Devices = assets.ListDevicesAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            AssetTemplates = assets.ListTemplatesAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            Layouts = layouts.GetAllAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).ToList(),
            ScadaEngineering = scadaPackage,
            AlarmRules = alarms.GetRulesAsync().GetAwaiter().GetResult().OrderBy(x => x.Id, StringComparer.Ordinal).Select(ClearSuppression).ToList(),
            Runtime = PortableRuntime(runtime),
        };
        return new ConfigurationRetirementStore(factory).ActiveProjection(document);
    }

    private static IEnumerable<IndustrialAsset> TopologicalAssets(IReadOnlyList<IndustrialAsset> source)
    {
        var remaining = source.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        while (remaining.Count > 0)
        {
            var ready = remaining.Values
                .Where(x => string.IsNullOrWhiteSpace(x.ParentId) || emitted.Contains(x.ParentId!))
                .OrderBy(x => x.Id, StringComparer.Ordinal)
                .ToList();
            if (ready.Count == 0)
                throw new InvalidDataException("Asset hierarchy contains a cycle or an unresolved parent ordering.");
            foreach (var asset in ready)
            {
                remaining.Remove(asset.Id);
                emitted.Add(asset.Id);
                yield return asset;
            }
        }
    }

    private static void EnsureSaved(string kind, string id, string? error)
    {
        if (!string.IsNullOrWhiteSpace(error))
            throw new InvalidOperationException($"{kind} '{id}' could not be applied to candidate: {error}");
    }

    private static void VacuumInto(ISqliteConnectionFactory factory, string destination)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"VACUUM INTO '{destination.Replace("'", "''", StringComparison.Ordinal)}';";
        command.ExecuteNonQuery();
    }

    private static SqliteConnectionFactory Factory(string databasePath) =>
        new(Options.Create(new SqliteOptions
        {
            ConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Pooling = false,
            }.ToString(),
        }));

    private static T ReadRequired<T>(
        string path,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Required activation artifact was not found.", path);
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, typeInfo)
            ?? throw new InvalidDataException($"Activation artifact '{Path.GetFileName(path)}' is empty or invalid.");
    }

    private static void WriteResult(string packageRoot, ConfigurationActivationResult result)
    {
        Directory.CreateDirectory(packageRoot);
        BackupArtifactIntegrity.WriteJsonAtomicallyAsync(
            Path.Combine(packageRoot, ResultFileName),
            result).GetAwaiter().GetResult();
    }

    private static void WritePlanState(string planPath, ConfigurationApplyPlan plan, string state) =>
        BackupArtifactIntegrity.WriteJsonAtomicallyAsync(
            planPath,
            plan with { State = state }).GetAwaiter().GetResult();

    private static void TryMarkPlanFailed(string planPath)
    {
        try
        {
            var plan = ReadRequired(planPath, ConfigurationApplyJsonContext.Default.ConfigurationApplyPlan);
            WritePlanState(planPath, plan, ConfigurationApplyPlanStates.ActivationFailed);
        }
        catch { }
    }

    private static void DeleteArtifacts(string databasePath)
    {
        try { if (File.Exists(databasePath)) File.Delete(databasePath); } catch { }
        try
        {
            var metadata = BackupArtifactIntegrity.MetadataPath(databasePath);
            if (File.Exists(metadata)) File.Delete(metadata);
        }
        catch { }
    }

    private static ScadaAlarmRule ClearSuppression(ScadaAlarmRule source) => new()
    {
        Id = source.Id,
        TagId = source.TagId,
        Name = source.Name,
        Description = source.Description,
        Message = source.Message,
        AssetId = source.AssetId,
        SemanticRole = source.SemanticRole,
        Priority = source.Priority,
        AcknowledgementRequired = source.AcknowledgementRequired,
        Latched = source.Latched,
        ConfigurationVersion = source.ConfigurationVersion,
        ArchivedAt = source.ArchivedAt,
        Severity = source.Severity,
        AlarmType = source.AlarmType,
        ThresholdValue = source.ThresholdValue,
        Deadband = source.Deadband,
        DelayOnSeconds = source.DelayOnSeconds,
        DelayOffSeconds = source.DelayOffSeconds,
        IsEnabled = source.IsEnabled,
        NotifyEmail = source.NotifyEmail,
        AutoCreateWorkOrder = source.AutoCreateWorkOrder,
        SuppressUntil = null,
        SuppressReason = null,
        SuppressedBy = null,
        SuppressedAt = null,
        SuppressionSource = null,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
    };

    private static PortableRuntimeSettings PortableRuntime(RuntimeConfig config) => new()
    {
        Deadband = config.Deadband,
        MqttHost = config.MqttHost,
        MqttPort = config.MqttPort,
        MqttTopic = config.MqttTopic,
        MqttClientId = config.MqttClientId,
        MqttUsername = config.MqttUsername,
        RequiresMqttPassword = !string.IsNullOrEmpty(config.MqttPassword),
        MqttUseTls = config.MqttUseTls,
        MqttCaCertificatePath = config.MqttCaCertificatePath,
        MqttClientCertificatePath = config.MqttClientCertificatePath,
        RequiresMqttClientCertificatePassword = !string.IsNullOrEmpty(config.MqttClientCertificatePassword),
        MqttTlsTargetHost = config.MqttTlsTargetHost,
        MqttCheckCertificateRevocation = config.MqttCheckCertificateRevocation,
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

    private static void SortScada(ScadaPackage package)
    {
        package.Screens = package.Screens.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        package.Revisions = package.Revisions.OrderBy(x => x.ScreenId, StringComparer.Ordinal).ThenBy(x => x.Revision).ToList();
        package.Templates = package.Templates.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
        package.TemplateRevisions = package.TemplateRevisions.OrderBy(x => x.TemplateId, StringComparer.Ordinal).ThenBy(x => x.Revision).ToList();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConfigurationActivationQueueRequest))]
[JsonSerializable(typeof(ConfigurationActivationRequest))]
[JsonSerializable(typeof(ConfigurationActivationResult))]
[JsonSerializable(typeof(ConfigurationActivationStatus))]
internal sealed partial class ConfigurationActivationJsonContext : JsonSerializerContext;
