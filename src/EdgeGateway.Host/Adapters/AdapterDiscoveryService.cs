using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using FluentModbus;
using Opc.Ua;
using Opc.Ua.Client;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Otomatik ağ/cihaz keşif motoru. Bir IP aralığını protokole göre paralel tarar:
///   • Modbus TCP  — TCP soketi + slave kimlik aralığında Modbus okuma probu.
///   • OPC UA      — TCP reachability plus OPC UA endpoint discovery.
///   • MQTT        — TCP soketi + CONNECT/CONNACK el sıkışması.
/// Bulunan çevrimiçi cihazları döndürür (toplu içe aktarım için).
/// </summary>
public sealed class AdapterDiscoveryService
{
    private const int MaxHosts = 512;      // aralık üst sınırı (kötüye kullanımı önler)
    private const int MaxConcurrency = 64; // eşzamanlı probe sayısı

    private readonly ILogger<AdapterDiscoveryService> _logger;
    private static readonly ITelemetryContext OpcTelemetry = DefaultTelemetry.Create(_ => { });

    public AdapterDiscoveryService(ILogger<AdapterDiscoveryService> logger) => _logger = logger;

    public async Task<DeviceDiscoveryResult> DiscoverDevicesAsync(DeviceDiscoveryRequest req, CancellationToken ct)
    {
        var proto = AdapterTypeKey.Normalize(req.Protocol);
        var timeout = Math.Clamp(req.TimeoutMs <= 0 ? 500 : req.TimeoutMs, 100, 5000);
        var port = req.Port > 0 ? req.Port : DefaultPort(proto);

        var hosts = ExpandRange(req.StartIp, req.EndIp);
        if (hosts.Count == 0)
        {
            return new DeviceDiscoveryResult { Error = "Geçersiz IP aralığı (StartIp/EndIp)." };
        }

        _logger.LogInformation(
            "Cihaz keşfi: {Proto} {Count} host tarıyor ({Start}..{End}) port {Port}.",
            proto, hosts.Count, req.StartIp, req.EndIp ?? req.StartIp, port);

        var found = new ConcurrentBag<DiscoveredDevice>();
        using var sem = new SemaphoreSlim(MaxConcurrency);
        var sw = Stopwatch.StartNew();

        var tasks = hosts.Select(async ip =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var probeSw = Stopwatch.StartNew();
                if (!await TcpOpenAsync(ip, port, timeout, ct).ConfigureAwait(false))
                {
                    return;
                }
                probeSw.Stop();
                var rtt = probeSw.ElapsedMilliseconds;

                switch (proto)
                {
                    case AdapterTypeKey.Modbus:
                        ProbeModbus(ip, port, req, rtt, found);
                        break;
                    case AdapterTypeKey.Mqtt:
                        var isBroker = await MqttHandshakeAsync(ip, port, timeout, ct).ConfigureAwait(false);
                        if (isBroker) found.Add(NewDevice(ip, port, 0, req.Protocol, "MQTT Broker (CONNACK verified)", rtt));
                        break;
                    default: // OPC UA
                        if (await OpcUaEndpointAsync(ip, port, timeout, ct).ConfigureAwait(false))
                            found.Add(NewDevice(ip, port, 0, req.Protocol, "OPC UA Server (endpoint verified)", rtt));
                        break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Probe hatası {Ip}:{Port}", ip, port);
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
        sw.Stop();

        return new DeviceDiscoveryResult
        {
            Devices = found.OrderBy(d => IpToUInt(d.Ip)).ThenBy(d => d.SlaveId).ToList(),
            ScannedHosts = hosts.Count,
            DurationMs = sw.ElapsedMilliseconds,
        };
    }

    // ─────────────────────────── protokol probları

    private static void ProbeModbus(
        string ip, int port, DeviceDiscoveryRequest req, long tcpRtt, ConcurrentBag<DiscoveredDevice> found)
    {
        var start = Math.Clamp(req.SlaveIdStart <= 0 ? 1 : req.SlaveIdStart, 1, 247);
        var end = Math.Clamp(req.SlaveIdEnd <= 0 ? start : req.SlaveIdEnd, start, 247);
        for (var unit = start; unit <= end; unit++)
        {
            try
            {
                using var client = new ModbusTcpClient { ConnectTimeout = 1500, ReadTimeout = 1500 };
                client.Connect(new IPEndPoint(IPAddress.Parse(ip), port));
                _ = client.ReadHoldingRegisters<ushort>((byte)unit, 0, 1);
                found.Add(NewDevice(ip, port, unit, req.Protocol, $"Modbus Device (unit {unit})", tcpRtt));
            }
            catch (ModbusException)
            {
                // Cihaz Modbus konuşuyor ancak istisna döndü (ör. yasadışı adres) — yine de geçerli.
                found.Add(NewDevice(ip, port, unit, req.Protocol, $"Modbus Device (unit {unit})", tcpRtt));
            }
            catch
            {
                // Bu unit yanıt vermedi.
            }
        }

        // TCP-open without a Modbus response is only reachability, not discovery.
    }

    private static async Task<bool> OpcUaEndpointAsync(string ip, int port, int timeout, CancellationToken ct)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout);
            using var client = await DiscoveryClient.CreateAsync(
                new Uri($"opc.tcp://{ip}:{port}"),
                new EndpointConfiguration { OperationTimeout = timeout },
                OpcTelemetry,
                DiagnosticsMasks.None,
                linked.Token).ConfigureAwait(false);
            var endpoints = await client.GetEndpointsAsync(null, linked.Token).ConfigureAwait(false);
            return endpoints.Count > 0;
        }
        catch { return false; }
    }

    private static async Task<bool> MqttHandshakeAsync(string ip, int port, int timeout, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await tcp.ConnectAsync(IPAddress.Parse(ip), port, cts.Token).ConfigureAwait(false);
            var stream = tcp.GetStream();

            // MQTT 3.1.1 CONNECT paketi (temiz oturum, client id "edge-scan").
            byte[] connect =
            {
                0x10, 0x14,
                0x00, 0x04, (byte)'M', (byte)'Q', (byte)'T', (byte)'T',
                0x04, 0x02, 0x00, 0x3C,
                0x00, 0x08, (byte)'e', (byte)'d', (byte)'g', (byte)'e', (byte)'-', (byte)'s', (byte)'c', (byte)'n',
            };
            await stream.WriteAsync(connect, cts.Token).ConfigureAwait(false);

            var buf = new byte[4];
            var read = await stream.ReadAsync(buf, cts.Token).ConfigureAwait(false);
            // CONNACK fixed header = 0x20.
            return read >= 1 && buf[0] == 0x20;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> TcpOpenAsync(string ip, int port, int timeout, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await tcp.ConnectAsync(IPAddress.Parse(ip), port, cts.Token).ConfigureAwait(false);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    // ─────────────────────────── yardımcılar

    private static DiscoveredDevice NewDevice(string ip, int port, int slaveId, string protocol, string name, long rtt) =>
        new()
        {
            Ip = ip,
            Port = port,
            SlaveId = slaveId,
            Protocol = protocol,
            ServerName = name,
            ResponseTimeMs = rtt,
        };

    private static int DefaultPort(string proto) => proto switch
    {
        AdapterTypeKey.Modbus => 502,
        AdapterTypeKey.Mqtt => 1883,
        _ => 4840,
    };

    /// <summary>StartIp..EndIp (dahil) aralığını IPv4 listesine açar (üst sınır: <see cref="MaxHosts"/>).</summary>
    private static List<string> ExpandRange(string startIp, string? endIp)
    {
        if (!TryIp(startIp, out var start)) return new List<string>();
        var end = start;
        if (!string.IsNullOrWhiteSpace(endIp) && TryIp(endIp!, out var e)) end = e;
        if (end < start) (start, end) = (end, start);
        if (end - start + 1 > MaxHosts) end = start + MaxHosts - 1;

        var list = new List<string>();
        for (var v = start; v <= end; v++) list.Add(UIntToIp(v));
        return list;
    }

    private static bool TryIp(string s, out uint value)
    {
        value = 0;
        if (!IPAddress.TryParse(s.Trim(), out var addr) || addr.AddressFamily != AddressFamily.InterNetwork)
            return false;
        value = IpToUInt(addr.ToString());
        return true;
    }

    private static uint IpToUInt(string ip)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4) return 0;
        uint v = 0;
        foreach (var p in parts) v = (v << 8) | (byte.TryParse(p, out var b) ? b : (byte)0);
        return v;
    }

    private static string UIntToIp(uint v) =>
        $"{(v >> 24) & 0xFF}.{(v >> 16) & 0xFF}.{(v >> 8) & 0xFF}.{v & 0xFF}";
}

// ─────────────────────────── DTO'lar

public sealed class DeviceDiscoveryRequest
{
    public string Protocol { get; set; } = "ModbusTcp";
    public string StartIp { get; set; } = string.Empty;
    public string? EndIp { get; set; }
    public int Port { get; set; }
    public int SlaveIdStart { get; set; } = 1;
    public int SlaveIdEnd { get; set; } = 5;
    public int TimeoutMs { get; set; } = 500;
}

public sealed class DiscoveredDevice
{
    public string Ip { get; set; } = string.Empty;
    public int Port { get; set; }
    public int SlaveId { get; set; }
    public string Protocol { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public long ResponseTimeMs { get; set; }
}

public sealed class DeviceDiscoveryResult
{
    public List<DiscoveredDevice> Devices { get; set; } = new();
    public int ScannedHosts { get; set; }
    public long DurationMs { get; set; }
    public string? Error { get; set; }
}
