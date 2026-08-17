using System.Net;
using System.Net.Sockets;
using EdgeGateway.Host.Adapters;
using Microsoft.Extensions.Logging.Abstractions;

namespace EdgeGateway.Core.Tests;

public sealed class ProtocolDiscoveryQualificationTests
{
    [Fact]
    public async Task Tcp_open_without_opcua_endpoint_is_not_reported_as_opcua()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var accept = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync(cancellation.Token);
            await Task.Delay(1000, cancellation.Token);
        }, cancellation.Token);

        var service = new AdapterDiscoveryService(NullLogger<AdapterDiscoveryService>.Instance);
        var result = await service.DiscoverDevicesAsync(new DeviceDiscoveryRequest
        {
            Protocol = "OpcUa", StartIp = "127.0.0.1", Port = port, TimeoutMs = 300,
        }, cancellation.Token);

        Assert.Empty(result.Devices);
        await accept;
    }
}
