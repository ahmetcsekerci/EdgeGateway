using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;

namespace EdgeGateway.Host.Migration;

public static class MigrationEndpoints
{
    public static void MapMigrationApi(this WebApplication app)
    {
        var group = app.MapGroup("/api/migrations");
        group.MapGet("/", ListProjects);
        group.MapGet("/{id}", GetProject);
        group.MapPost("/", CreateProject);
        group.MapGet("/{id}/mappings", GetMappings);
        group.MapPut("/{id}/mappings", ReplaceMappings);
        group.MapPost("/{id}/start-shadow", StartShadow);
        group.MapPost("/{id}/reference-samples", IngestReferenceSamples);
        group.MapGet("/{id}/parity", GetParity);
    }

    private static async Task<IResult> ListProjects(BrownfieldMigrationService service, CancellationToken ct) =>
        Results.Ok(await service.ListProjectsAsync(ct));

    private static async Task<IResult> GetProject(BrownfieldMigrationService service, string id, CancellationToken ct)
    {
        var project = await service.GetProjectAsync(id, ct);
        return project is null ? Results.NotFound() : Results.Ok(project);
    }

    private static async Task<IResult> CreateProject(
        BrownfieldMigrationService service,
        CreateMigrationProjectRequest request,
        CancellationToken ct)
    {
        try
        {
            var created = await service.CreateProjectAsync(
                request.Name ?? string.Empty,
                request.SourceSystem ?? string.Empty,
                request.Scope,
                request.RequiredParityPercent ?? 99.5,
                request.RequiredCoveragePercent ?? 100.0,
                ct);
            return Results.Created($"/api/migrations/{created.Id}", created);
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> GetMappings(BrownfieldMigrationService service, string id, CancellationToken ct)
    {
        try
        {
            if (await service.GetProjectAsync(id, ct) is null) return Results.NotFound();
            return Results.Ok(await service.GetMappingsAsync(id, ct));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> ReplaceMappings(
        BrownfieldMigrationService service,
        string id,
        ReplaceMigrationMappingsRequest request,
        CancellationToken ct)
    {
        try
        {
            return Results.Ok(await service.ReplaceMappingsAsync(id, request.Mappings, ct));
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> StartShadow(BrownfieldMigrationService service, string id, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await service.StartShadowAsync(id, ct));
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> IngestReferenceSamples(
        BrownfieldMigrationService service,
        string id,
        ShadowReferenceBatchRequest request,
        CancellationToken ct)
    {
        try
        {
            var accepted = await service.IngestReferenceSamplesAsync(id, request.Samples, ct);
            return Results.Ok(new ShadowReferenceIngestResult { Accepted = accepted });
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new ErrorResponse { Error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Conflict(new ErrorResponse { Error = ex.Message });
        }
    }

    private static async Task<IResult> GetParity(BrownfieldMigrationService service, string id, CancellationToken ct)
    {
        try
        {
            return Results.Ok(await service.GetParityReportAsync(id, ct));
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound();
        }
    }
}

public sealed class CreateMigrationProjectRequest
{
    public string? Name { get; set; }
    public string? SourceSystem { get; set; }
    public string? Scope { get; set; }
    public double? RequiredParityPercent { get; set; }
    public double? RequiredCoveragePercent { get; set; }
}

public sealed class ReplaceMigrationMappingsRequest
{
    public List<ShadowTagMapping> Mappings { get; set; } = [];
}

public sealed class ShadowReferenceBatchRequest
{
    public List<ShadowReferenceSample> Samples { get; set; } = [];
}

public sealed class ShadowReferenceIngestResult
{
    public int Accepted { get; set; }
}
