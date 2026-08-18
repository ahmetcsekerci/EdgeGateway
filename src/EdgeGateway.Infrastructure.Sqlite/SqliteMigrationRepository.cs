using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Data.Sqlite;

namespace EdgeGateway.Infrastructure.Sqlite;

public sealed class SqliteMigrationRepository : IMigrationRepository
{
    private readonly ISqliteConnectionFactory _db;

    public SqliteMigrationRepository(ISqliteConnectionFactory db) => _db = db;

    public async Task<IReadOnlyList<MigrationProject>> GetProjectsAsync(CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id,name,source_system,scope,state,required_parity_percent,required_coverage_percent,created_at,updated_at
            FROM migration_projects ORDER BY created_at DESC
            """;
        var result = new List<MigrationProject>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) result.Add(MapProject(reader));
        return result;
    }

    public async Task<MigrationProject?> GetProjectAsync(string projectId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id,name,source_system,scope,state,required_parity_percent,required_coverage_percent,created_at,updated_at
            FROM migration_projects WHERE id=@id
            """;
        cmd.Parameters.AddWithValue("@id", projectId);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapProject(reader) : null;
    }

    public async Task<MigrationProject> CreateProjectAsync(MigrationProject project, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(project.Id)) project.Id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        if (project.CreatedAt == default) project.CreatedAt = now;
        project.UpdatedAt = now;

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO migration_projects
              (id,name,source_system,scope,state,required_parity_percent,required_coverage_percent,created_at,updated_at)
            VALUES(@id,@name,@source,@scope,@state,@parity,@coverage,@created,@updated)
            """;
        BindProject(cmd, project);
        await cmd.ExecuteNonQueryAsync(ct);
        return project;
    }

    public async Task<MigrationProject?> UpdateProjectAsync(MigrationProject project, CancellationToken ct = default)
    {
        project.UpdatedAt = DateTimeOffset.UtcNow;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE migration_projects SET
              name=@name,source_system=@source,scope=@scope,state=@state,
              required_parity_percent=@parity,required_coverage_percent=@coverage,updated_at=@updated
            WHERE id=@id
            """;
        BindProject(cmd, project);
        return await cmd.ExecuteNonQueryAsync(ct) == 0 ? null : project;
    }

    public async Task<IReadOnlyList<ShadowTagMapping>> GetMappingsAsync(string projectId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id,project_id,legacy_tag,edge_tag_id,absolute_tolerance,relative_tolerance_percent,
                   max_age_seconds,enabled,engineering_unit,updated_at
            FROM migration_tag_mappings WHERE project_id=@project ORDER BY legacy_tag
            """;
        cmd.Parameters.AddWithValue("@project", projectId);
        var result = new List<ShadowTagMapping>();
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new ShadowTagMapping
            {
                Id = reader.GetString(0),
                ProjectId = reader.GetString(1),
                LegacyTag = reader.GetString(2),
                EdgeTagId = reader.GetString(3),
                AbsoluteTolerance = reader.GetDouble(4),
                RelativeTolerancePercent = reader.GetDouble(5),
                MaxAgeSeconds = reader.GetInt32(6),
                Enabled = reader.GetInt32(7) != 0,
                EngineeringUnit = reader.GetString(8),
                UpdatedAt = Parse(reader.GetString(9))
            });
        }
        return result;
    }

    public async Task ReplaceMappingsAsync(string projectId, IReadOnlyList<ShadowTagMapping> mappings, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        using (var delete = conn.CreateCommand())
        {
            delete.Transaction = tx;
            delete.CommandText = "DELETE FROM migration_tag_mappings WHERE project_id=@project";
            delete.Parameters.AddWithValue("@project", projectId);
            await delete.ExecuteNonQueryAsync(ct);
        }

        foreach (var mapping in mappings)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO migration_tag_mappings
                  (id,project_id,legacy_tag,edge_tag_id,absolute_tolerance,relative_tolerance_percent,
                   max_age_seconds,enabled,engineering_unit,updated_at)
                VALUES(@id,@project,@legacy,@edge,@absolute,@relative,@age,@enabled,@unit,@updated)
                """;
            cmd.Parameters.AddWithValue("@id", string.IsNullOrWhiteSpace(mapping.Id) ? Guid.NewGuid().ToString("N") : mapping.Id);
            cmd.Parameters.AddWithValue("@project", projectId);
            cmd.Parameters.AddWithValue("@legacy", mapping.LegacyTag.Trim());
            cmd.Parameters.AddWithValue("@edge", mapping.EdgeTagId.Trim());
            cmd.Parameters.AddWithValue("@absolute", mapping.AbsoluteTolerance);
            cmd.Parameters.AddWithValue("@relative", mapping.RelativeTolerancePercent);
            cmd.Parameters.AddWithValue("@age", mapping.MaxAgeSeconds);
            cmd.Parameters.AddWithValue("@enabled", mapping.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("@unit", mapping.EngineeringUnit?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("@updated", Iso(DateTimeOffset.UtcNow));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        tx.Commit();
    }

    public async Task UpsertReferenceSamplesAsync(string projectId, IReadOnlyList<ShadowReferenceSample> samples, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var tx = conn.BeginTransaction();
        foreach (var sample in samples)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO migration_reference_latest(project_id,legacy_tag,value,timestamp,quality)
                VALUES(@project,@legacy,@value,@timestamp,@quality)
                ON CONFLICT(project_id,legacy_tag) DO UPDATE SET
                  value=excluded.value,
                  timestamp=excluded.timestamp,
                  quality=excluded.quality
                WHERE julianday(excluded.timestamp) >= julianday(migration_reference_latest.timestamp)
                """;
            cmd.Parameters.AddWithValue("@project", projectId);
            cmd.Parameters.AddWithValue("@legacy", sample.LegacyTag.Trim());
            cmd.Parameters.AddWithValue("@value", sample.Value);
            cmd.Parameters.AddWithValue("@timestamp", Iso(sample.Timestamp));
            cmd.Parameters.AddWithValue("@quality", string.IsNullOrWhiteSpace(sample.Quality) ? "Good" : sample.Quality.Trim());
            await cmd.ExecuteNonQueryAsync(ct);
        }
        tx.Commit();
    }

    public async Task<IReadOnlyDictionary<string, ShadowReferenceSample>> GetLatestReferenceSamplesAsync(string projectId, CancellationToken ct = default)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT project_id,legacy_tag,value,timestamp,quality
            FROM migration_reference_latest WHERE project_id=@project
            """;
        cmd.Parameters.AddWithValue("@project", projectId);
        var result = new Dictionary<string, ShadowReferenceSample>(StringComparer.OrdinalIgnoreCase);
        using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var sample = new ShadowReferenceSample
            {
                ProjectId = reader.GetString(0),
                LegacyTag = reader.GetString(1),
                Value = reader.GetDouble(2),
                Timestamp = Parse(reader.GetString(3)),
                Quality = reader.GetString(4)
            };
            result[sample.LegacyTag] = sample;
        }
        return result;
    }

    private static void BindProject(SqliteCommand cmd, MigrationProject project)
    {
        cmd.Parameters.AddWithValue("@id", project.Id);
        cmd.Parameters.AddWithValue("@name", project.Name.Trim());
        cmd.Parameters.AddWithValue("@source", project.SourceSystem.Trim());
        cmd.Parameters.AddWithValue("@scope", project.Scope?.Trim() ?? string.Empty);
        cmd.Parameters.AddWithValue("@state", project.State.ToString());
        cmd.Parameters.AddWithValue("@parity", project.RequiredParityPercent);
        cmd.Parameters.AddWithValue("@coverage", project.RequiredCoveragePercent);
        cmd.Parameters.AddWithValue("@created", Iso(project.CreatedAt));
        cmd.Parameters.AddWithValue("@updated", Iso(project.UpdatedAt));
    }

    private static MigrationProject MapProject(SqliteDataReader reader)
    {
        Enum.TryParse<MigrationProjectState>(reader.GetString(4), true, out var state);
        return new MigrationProject
        {
            Id = reader.GetString(0),
            Name = reader.GetString(1),
            SourceSystem = reader.GetString(2),
            Scope = reader.GetString(3),
            State = state,
            RequiredParityPercent = reader.GetDouble(5),
            RequiredCoveragePercent = reader.GetDouble(6),
            CreatedAt = Parse(reader.GetString(7)),
            UpdatedAt = Parse(reader.GetString(8))
        };
    }

    private static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);
    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
