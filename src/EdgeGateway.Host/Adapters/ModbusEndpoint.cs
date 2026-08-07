using System.Net;
using System.Net.Sockets;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Modbus TCP uç noktası çözümleme yardımcısı.
///
/// SORUN: FluentModbus'un <c>ModbusTcpClient.Connect(string)</c> aşırı yüklemesi
/// dahili olarak <see cref="IPEndPoint.Parse(string)"/> kullanır; bu yalnızca
/// SAYISAL IP kabul eder. "modbus-sim" gibi bir konteyner/DNS adı verildiğinde
/// "An invalid IPEndPoint was specified" hatası fırlatır.
///
/// ÇÖZÜM: Ana makine adını burada DNS ile çözüp <see cref="IPEndPoint"/>
/// aşırı yüklemesine geçiyoruz. Böylece hem discovery hem de canlı adaptör
/// konteyner adlarıyla (Docker) ve gerçek DNS adlarıyla çalışır.
/// </summary>
public static class ModbusEndpoint
{
    /// <summary>
    /// "host" veya "host:port" değerini bir <see cref="IPEndPoint"/>'e çözer.
    /// Zaten IP ise doğrudan kullanılır; değilse IPv4 tercih edilerek DNS'ten çözülür.
    /// </summary>
    public static IPEndPoint Resolve(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            host = "127.0.0.1";
        }

        // Zaten sayısal IP mi?
        if (IPAddress.TryParse(host, out var literal))
        {
            return new IPEndPoint(literal, port);
        }

        // DNS çözümlemesi — IPv4 önceliklidir (Modbus cihazları genelde IPv4).
        var addresses = Dns.GetHostAddresses(host);
        if (addresses.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        var ipv4 = Array.Find(addresses, a => a.AddressFamily == AddressFamily.InterNetwork);
        return new IPEndPoint(ipv4 ?? addresses[0], port);
    }
}
