using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.Workers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Adapters;

/// <summary>Multi-device adapter management and diagnostics endpoints.</summary>
public static class AdapterEndpoints
{
    public static void MapAdapterApi(this WebApplication app)
    {
        var a = app.MapGroup("/api/adapters");

        a.MapGet("/", ListInstances);
        a.MapGet("/diagnostics", GetDiagnostics);
        a.MapGet("/{id}/commissioning", GetCommissioning);
        a.MapPost("/", CreateInstance);
        a.MapPost("/test", TestConnection);
        a.MapPost("/discover-devices", DiscoverDevices);
        a.MapPost("/apply", Apply);
        a.MapPut("/{id}", UpdateInstance);
        a.MapDelete("/{id}", DeleteInstance);
        a.MapPost("/{id}/reconnect", Reconnect);
    }

    private static async Task<IResult> ListInstances(AdapterManager manager, CancellationToken ct)
        => Results.Ok(await manager.ListWithHealthAsync(ct));

    private static async Task<IResult> GetDiagnostics(
        IAdapterInstanceRepository repo,
        ProtocolAdapterRegistry registry,
        TimeProvider clock,
        CancellationToken ct)
    {
        var records = await repo.GetAllAsync(ct);
        var now = clock.GetUtcNow();
        var snapshots = records
            .Select(record => AdapterDiagnostics.Create(record, registry.Get(record.Id), now))
            .ToList();
        return Results.Ok(snapshots);
    }

    private static async Task<IResult> GetCommissioning(
        AdapterManager manager,
        IAdapterInstanceRepository adapterRepo,
        ITagRepository tagRepo,
        IngestionWorker ingestion,
        TimeProvider clock,
        string id,
        CancellationToken ct)
    {
        var record = await adapterRepo.GetByIdAsync(id, ct);
        if (record is null)
            return Results.NotFound(new ErrorResponse { Error = $"'{id}' kimlikli adaptör bulunamadı." });

        var status = (await manager.ListWithHealthAsync(ct))
            .FirstOrDefault(s => string.Equals(s.Instance.Id, id, StringComparison.OrdinalIgnoreCase));
        var tags = (await tagRepo.GetAllAsync(ct))
            .Where(t => t.Enabled && !t.IsCalculated && string.Equals(t.AdapterInstance, id, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var liveValues = ingestion.GetLastKnownValues().ToList();

        return Results.Ok(CommissioningAssessment.Create(record, status, tags, liveValues, clock.GetUtcNow()));
    }

    private static async Task<IResult> CreateInstance(
        AdapterManager manager,
        IAdapterInstanceRepository repo,
        [FromBody] AdapterInstanceRecord request,
        CancellationToken ct)
    {
        var error = Validate(request);
        if (error is not null) return Results.BadRequest(new ErrorResponse { Error = error });

        if (string.IsNullOrWhiteSpace(request.Id))
            request.Id = $"{AdapterTypeKey.Normalize(request.Protocol)}-{Guid.NewGuid().ToString("N")[..6]}";

        if (await repo.GetByIdAsync(request.Id, ct) is not null)
            return Results.Conflict(new ErrorResponse { Error = $"'{request.Id}' kimlikli adaptör zaten mevcut." });

        var created = await manager.CreateAsync(request, ct);
        return Results.Created($"/api/adapters/{created.Id}", created);
    }

    private static async Task<IResult> UpdateInstance(
        AdapterManager manager,
        string id,
        [FromBody] AdapterInstanceRecord request,
        CancellationToken ct)
    {
        var error = Validate(request);
        if (error is not null) return Results.BadRequest(new ErrorResponse { Error = error });

        var updated = await manager.UpdateAsync(id, request, ct);
        return updated is null
            ? Results.NotFound(new ErrorResponse { Error = $"'{id}' kimlikli adaptör bulunamadı." })
            : Results.Ok(updated);
    }

    private static async Task<IResult> DeleteInstance(AdapterManager manager, string id, CancellationToken ct)
        => await manager.DeleteAsync(id, ct)
            ? Results.NoContent()
            : Results.NotFound(new ErrorResponse { Error = $"'{id}' kimlikli adaptör bulunamadı." });

    private static async Task<IResult> TestConnection(
        AdapterProvisioningService provisioning,
        [FromBody] AdapterTestRequest request,
        CancellationToken ct)
        => Results.Ok(await provisioning.TestConnectionAsync(request.Protocol, request.Host, request.Port, ct));

    private static async Task<IResult> Apply(AdapterProvisioningService provisioning, CancellationToken ct)
        => Results.Ok(await provisioning.ApplyAsync(ct));

    private static async Task<IResult> DiscoverDevices(
        AdapterDiscoveryService discovery,
        [FromBody] DeviceDiscoveryRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.StartIp))
            return Results.BadRequest(new ErrorResponse { Error = "StartIp zorunludur." });

        return Results.Ok(await discovery.DiscoverDevicesAsync(request, ct));
    }

    private static async Task<IResult> Reconnect(AdapterManager manager, string id, CancellationToken ct)
    {
        var health = await manager.ReconnectAsync(id, ct);
        return health is null
            ? Results.NotFound(new AdapterReconnectResult { Instance = id, Health = "NotFound" })
            : Results.Ok(new AdapterReconnectResult { Instance = id, Health = health });
    }

    private static readonly HashSet<string> ValidProtocols =
        new(new[]
        {
            AdapterTypeKey.OpcUa, AdapterTypeKey.Modbus, AdapterTypeKey.Mqtt,
            AdapterTypeKey.ModbusRtu, AdapterTypeKey.SparkplugB,
        });

    private static string? Validate(AdapterInstanceRecord r)
    {
        if (string.IsNullOrWhiteSpace(r.Protocol) || !ValidProtocols.Contains(AdapterTypeKey.Normalize(r.Protocol)))
            return "protocol geçersiz — ModbusTcp | OpcUa | Mqtt bekleniyor.";
        if (string.IsNullOrWhiteSpace(r.Host))
            return "host zorunludur.";
        if (r.Port is < 1 or > 65535)
            return "port 1 ile 65535 arasında olmalıdır.";
        return null;
    }
}
