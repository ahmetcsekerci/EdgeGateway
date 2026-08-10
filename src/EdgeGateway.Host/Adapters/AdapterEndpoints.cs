using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Çok-cihazlı adaptör örneği yönetimi ve tanılama uç noktaları (<c>/api/adapters</c>).
/// Tüm yöntemler mutasyondur ve <see cref="Api.JwtAuthMiddleware"/> tarafından en az
/// Supervisor rolü gerektirir (sistem yapılandırması ile aynı seviye).
/// </summary>
public static class AdapterEndpoints
{
    public static void MapAdapterApi(this WebApplication app)
    {
        var a = app.MapGroup("/api/adapters");

        a.MapGet("/", ListInstances);          // Tüm adaptör örnekleri + canlı sağlık
        a.MapPost("/", CreateInstance);        // Yeni cihaz/adaptör örneği oluştur
        a.MapPost("/test", TestConnection);    // TCP/protokol probe (herhangi hedef)
        a.MapPost("/discover-devices", DiscoverDevices); // IP aralığı ağ/cihaz taraması
        a.MapPost("/apply", Apply);            // Varsayılan örnekleri RuntimeConfig'den yenile (legacy)
        a.MapPut("/{id}", UpdateInstance);     // Örnek IP/Port/ayarlarını güncelle
        a.MapDelete("/{id}", DeleteInstance);  // Örneği sil
        a.MapPost("/{id}/reconnect", Reconnect); // Tek örneği zorla yeniden bağla
    }

    private static async Task<IResult> ListInstances(AdapterManager manager, CancellationToken ct)
        => Results.Ok(await manager.ListWithHealthAsync(ct));

    private static async Task<IResult> CreateInstance(
        AdapterManager manager,
        IAdapterInstanceRepository repo,
        [FromBody] AdapterInstanceRecord request,
        CancellationToken ct)
    {
        var error = Validate(request);
        if (error is not null) return Results.BadRequest(new ErrorResponse { Error = error });

        if (string.IsNullOrWhiteSpace(request.Id))
        {
            request.Id = $"{AdapterTypeKey.Normalize(request.Protocol)}-{Guid.NewGuid().ToString("N")[..6]}";
        }

        if (await repo.GetByIdAsync(request.Id, ct) is not null)
        {
            return Results.Conflict(new ErrorResponse { Error = $"'{request.Id}' kimlikli adaptör zaten mevcut." });
        }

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
    {
        var result = await provisioning.TestConnectionAsync(request.Protocol, request.Host, request.Port, ct);
        // Başarısız probe bile 200 döner — sonuç gövdedeki Success alanıyla taşınır (Toast bunu okur).
        return Results.Ok(result);
    }

    private static async Task<IResult> Apply(AdapterProvisioningService provisioning, CancellationToken ct)
        => Results.Ok(await provisioning.ApplyAsync(ct));

    private static async Task<IResult> DiscoverDevices(
        AdapterDiscoveryService discovery,
        [FromBody] DeviceDiscoveryRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.StartIp))
            return Results.BadRequest(new ErrorResponse { Error = "StartIp zorunludur." });

        var result = await discovery.DiscoverDevicesAsync(request, ct);
        return Results.Ok(result);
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
