using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace EdgeGateway.Host;

/// <summary>
/// Completes the runtime startup boundary with a real loopback liveness request.
/// This keeps equipment automatic while proving the HTTP plane can serve a
/// response before runtime workers consume CPU, database, or protocol resources.
/// </summary>
internal sealed class ManagementPlaneActivationService(
    IHostApplicationLifetime lifetime,
    IServer server) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(), started);
        await started.Task.WaitAsync(stoppingToken);

        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses
            .FirstOrDefault(value => value.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("No HTTP management listener was bound.");
        address = address.Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal)
            .Replace("[::]", "127.0.0.1", StringComparison.Ordinal);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        using var response = await client.GetAsync(
            $"{address.TrimEnd('/')}/health/live", stoppingToken);
        response.EnsureSuccessStatusCode();
    }
}
