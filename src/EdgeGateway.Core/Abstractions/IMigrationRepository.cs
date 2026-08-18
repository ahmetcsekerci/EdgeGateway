using EdgeGateway.Core.Models;

namespace EdgeGateway.Core.Abstractions;

public interface IMigrationRepository
{
    Task<IReadOnlyList<MigrationProject>> GetProjectsAsync(CancellationToken ct = default);
    Task<MigrationProject?> GetProjectAsync(string projectId, CancellationToken ct = default);
    Task<MigrationProject> CreateProjectAsync(MigrationProject project, CancellationToken ct = default);
    Task<MigrationProject?> UpdateProjectAsync(MigrationProject project, CancellationToken ct = default);

    Task<IReadOnlyList<ShadowTagMapping>> GetMappingsAsync(string projectId, CancellationToken ct = default);
    Task ReplaceMappingsAsync(string projectId, IReadOnlyList<ShadowTagMapping> mappings, CancellationToken ct = default);

    Task UpsertReferenceSamplesAsync(string projectId, IReadOnlyList<ShadowReferenceSample> samples, CancellationToken ct = default);
    Task<IReadOnlyDictionary<string, ShadowReferenceSample>> GetLatestReferenceSamplesAsync(string projectId, CancellationToken ct = default);
}
