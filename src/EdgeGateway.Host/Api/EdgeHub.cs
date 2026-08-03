using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Api;

/// <summary>
/// Gerçek zamanlı veri akışı ve ağ geçidi durumu için SignalR hub'ı.
/// React ön yüzüne WebSocket üzerinden canlı etiket değerleri ve alarm olayları gönderir.
/// </summary>
public sealed class EdgeHub : Hub
{
    /// <summary>İstemcinin belirli bir etiket grubuna abone olmasını sağlar.</summary>
    public async Task SubscribeToGroup(string groupName)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
    }

    /// <summary>İstemcinin etiket grubu aboneliğini iptal eder.</summary>
    public async Task UnsubscribeFromGroup(string groupName)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
    }
}