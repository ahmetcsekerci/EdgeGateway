using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Protokol adaptörü sağlama ve tanılama uç noktaları (<c>/api/adapters</c>).
/// Tüm yöntemler mutasyondur ve <see cref="Api.JwtAuthMiddleware"/> tarafından en az
/// Supervisor rolü gerektirir (sistem yapılandırması ile aynı seviye).
/// </summary>
public static class AdapterEndpoints
{
    public static void MapAdapterApi(this WebApplication app)
    {
        var a = app.MapGroup("/api/adapters");

        // Bağlantı testi (TCP probe).
        a.MapPost("/test", TestConnection);

        // Kaydedilmiş RuntimeConfig'i çalışan adaptörlere uygula ("Kaydet & Uygula").
        a.MapPost("/apply", Apply);

        // Tek bir adaptörü yeniden başlat ("Zorla Yeniden Bağlan").
        a.MapPost("/{instance}/reconnect", Reconnect);
    }

    private static async Task<IResult> TestConnection(
        AdapterProvisioningService provisioning,
        [FromBody] AdapterTestRequest request,
        CancellationToken ct)
    {
        var result = await provisioning.TestConnectionAsync(request.Protocol, request.Host, request.Port, ct);
        // Başarısız probe bile 200 döner — sonuç gövdedeki Success alanıyla taşınır (Toast bunu okur).
        return Results.Ok(result);
    }

    private static async Task<IResult> Apply(
        AdapterProvisioningService provisioning,
        CancellationToken ct)
    {
        var result = await provisioning.ApplyAsync(ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> Reconnect(
        AdapterProvisioningService provisioning,
        string instance,
        CancellationToken ct)
    {
        var result = await provisioning.ReconnectAsync(instance, ct);
        return result is null
            ? Results.NotFound(new AdapterReconnectResult { Instance = instance, Health = "NotFound" })
            : Results.Ok(result);
    }
}
