using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Migration;

/// <summary>
/// Vendor-neutral brownfield validation service. The incumbent SCADA remains authoritative;
/// EdgeGateway only observes and compares until a later reviewed cutover phase.
/// </summary>
public sealed class BrownfieldMigrationService
{
    private readonly IMigrationRepository _repository;
    private readonly ITagRepository _tags;
    private readonly IMonitoringService _monitoring;

    public BrownfieldMigrationService(IMigrationRepository repository, ITagRepository tags, IMonitoringService monitoring)
    {
        _repository = repository;
        _tags = tags;
        _monitoring = monitoring;
    }

    public Task<IReadOnlyList<MigrationProject>> ListProjectsAsync(CancellationToken ct = default) =>
        _repository.GetProjectsAsync(ct);

    public Task<MigrationProject?> GetProjectAsync(string id, CancellationToken ct = default) =>
        _repository.GetProjectAsync(id, ct);

    public async Task<MigrationProject> CreateProjectAsync(
        string name,
        string sourceSystem,
        string? scope,
        double requiredParityPercent,
        double requiredCoveragePercent,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Migration project name is required.");
        if (string.IsNullOrWhiteSpace(sourceSystem)) throw new ArgumentException("Legacy/source system is required.");
        ValidatePercent(requiredParityPercent, nameof(requiredParityPercent));
        ValidatePercent(requiredCoveragePercent, nameof(requiredCoveragePercent));

        return await _repository.CreateProjectAsync(new MigrationProject
        {
            Name = name.Trim(),
            SourceSystem = sourceSystem.Trim(),
            Scope = scope?.Trim() ?? string.Empty,
            RequiredParityPercent = requiredParityPercent,
            RequiredCoveragePercent = requiredCoveragePercent
        }, ct);
    }

    public async Task<IReadOnlyList<ShadowTagMapping>> ReplaceMappingsAsync(
        string projectId,
        IReadOnlyList<ShadowTagMapping> mappings,
        CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        if (project.State is MigrationProjectState.Approved or MigrationProjectState.Archived)
            throw new InvalidOperationException("Approved or archived migration scope cannot be remapped.");
        if (mappings.Count == 0) throw new ArgumentException("At least one shadow tag mapping is required.");

        var legacyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var edgeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<ShadowTagMapping>(mappings.Count);
        foreach (var mapping in mappings)
        {
            var legacy = mapping.LegacyTag?.Trim() ?? string.Empty;
            var edge = mapping.EdgeTagId?.Trim() ?? string.Empty;
            if (legacy.Length == 0 || edge.Length == 0)
                throw new ArgumentException("Both legacyTag and edgeTagId are required for every mapping.");
            if (!legacyIds.Add(legacy)) throw new ArgumentException($"Legacy tag '{legacy}' is mapped more than once.");
            if (!edgeIds.Add(edge)) throw new ArgumentException($"Edge tag '{edge}' is mapped more than once.");
            if (mapping.AbsoluteTolerance < 0 || mapping.RelativeTolerancePercent < 0)
                throw new ArgumentException($"Mapping '{legacy}' has a negative tolerance.");
            if (mapping.MaxAgeSeconds is < 1 or > 3600)
                throw new ArgumentException($"Mapping '{legacy}' maxAgeSeconds must be between 1 and 3600.");

            var tag = await _tags.GetByTagIdAsync(edge, ct)
                ?? throw new InvalidOperationException($"EdgeGateway tag '{edge}' does not exist.");
            if (!tag.Enabled)
                throw new InvalidOperationException($"EdgeGateway tag '{edge}' is disabled and cannot be shadow-qualified.");

            normalized.Add(new ShadowTagMapping
            {
                Id = string.IsNullOrWhiteSpace(mapping.Id) ? Guid.NewGuid().ToString("N") : mapping.Id,
                ProjectId = projectId,
                LegacyTag = legacy,
                EdgeTagId = edge,
                AbsoluteTolerance = mapping.AbsoluteTolerance,
                RelativeTolerancePercent = mapping.RelativeTolerancePercent,
                MaxAgeSeconds = mapping.MaxAgeSeconds,
                Enabled = mapping.Enabled,
                EngineeringUnit = string.IsNullOrWhiteSpace(mapping.EngineeringUnit) ? tag.Unit : mapping.EngineeringUnit.Trim(),
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }

        await _repository.ReplaceMappingsAsync(projectId, normalized, ct);
        return await _repository.GetMappingsAsync(projectId, ct);
    }

    public async Task<MigrationProject> StartShadowAsync(string projectId, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        if (project.State == MigrationProjectState.Shadow) return project;
        if (project.State != MigrationProjectState.Draft)
            throw new InvalidOperationException($"Migration project in state {project.State} cannot enter shadow mode.");
        var mappings = await _repository.GetMappingsAsync(projectId, ct);
        if (!mappings.Any(x => x.Enabled))
            throw new InvalidOperationException("Shadow mode requires at least one enabled tag mapping.");
        project.State = MigrationProjectState.Shadow;
        return (await _repository.UpdateProjectAsync(project, ct))!;
    }

    public async Task<int> IngestReferenceSamplesAsync(
        string projectId,
        IReadOnlyList<ShadowReferenceSample> samples,
        CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        if (project.State != MigrationProjectState.Shadow)
            throw new InvalidOperationException("Reference samples are accepted only while the migration project is in Shadow state.");
        if (samples.Count == 0) return 0;

        var mappings = await _repository.GetMappingsAsync(projectId, ct);
        var allowed = mappings.Where(x => x.Enabled).Select(x => x.LegacyTag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<ShadowReferenceSample>(samples.Count);
        foreach (var sample in samples)
        {
            var legacy = sample.LegacyTag?.Trim() ?? string.Empty;
            if (!allowed.Contains(legacy))
                throw new InvalidOperationException($"Reference tag '{legacy}' is not an enabled mapping in project {projectId}.");
            if (sample.Timestamp == default)
                throw new ArgumentException($"Reference tag '{legacy}' is missing a source timestamp.");
            if (sample.Timestamp > DateTimeOffset.UtcNow.AddMinutes(5))
                throw new ArgumentException($"Reference tag '{legacy}' timestamp is implausibly in the future.");
            normalized.Add(new ShadowReferenceSample
            {
                ProjectId = projectId,
                LegacyTag = legacy,
                Value = sample.Value,
                Timestamp = sample.Timestamp,
                Quality = string.IsNullOrWhiteSpace(sample.Quality) ? "Good" : sample.Quality.Trim()
            });
        }

        await _repository.UpsertReferenceSamplesAsync(projectId, normalized, ct);
        return normalized.Count;
    }

    public async Task<ShadowParityReport> GetParityReportAsync(string projectId, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        var mappings = await _repository.GetMappingsAsync(projectId, ct);
        var references = await _repository.GetLatestReferenceSamplesAsync(projectId, ct);
        var snapshots = await _monitoring.GetLatestSnapshotsAsync(ct);
        var edge = snapshots
            .Where(x => !string.IsNullOrWhiteSpace(x.TagId))
            .GroupBy(x => x.TagId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Timestamp).First(), StringComparer.OrdinalIgnoreCase);
        return ShadowParityEvaluator.Evaluate(project, mappings, references, edge, DateTimeOffset.UtcNow);
    }

    public Task<IReadOnlyList<ShadowTagMapping>> GetMappingsAsync(string projectId, CancellationToken ct = default) =>
        _repository.GetMappingsAsync(projectId, ct);

    private async Task<MigrationProject> RequireProjectAsync(string id, CancellationToken ct)
        => await _repository.GetProjectAsync(id, ct)
           ?? throw new KeyNotFoundException($"Migration project '{id}' was not found.");

    private static void ValidatePercent(double value, string name)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value is < 0 or > 100)
            throw new ArgumentOutOfRangeException(name, "Percentage must be between 0 and 100.");
    }
}
