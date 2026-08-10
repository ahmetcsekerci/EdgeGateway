using System.Text.Json.Nodes;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Kalıcı bir <see cref="AdapterInstanceRecord"/>'dan çalışan bir
/// <see cref="IProtocolAdapter"/> örneği üretir. Parametreler, önceki tekil
/// (hardcoded) yapılandırmalarla birebir uyumlu tutulur; böylece varsayılan
/// örnekler aynı şekilde bağlanır (geriye dönük uyumluluk).
/// </summary>
public sealed class AdapterInstanceFactory
{
    private readonly ILoggerFactory _loggerFactory;
    private readonly bool _opcUaAcceptUntrusted;

    public AdapterInstanceFactory(ILoggerFactory loggerFactory, bool opcUaAcceptUntrusted)
    {
        _loggerFactory = loggerFactory;
        _opcUaAcceptUntrusted = opcUaAcceptUntrusted;
    }

    /// <summary>Kayıttan bir adaptör örneği kurar. Bilinmeyen protokolde istisna atar.</summary>
    public IProtocolAdapter Build(AdapterInstanceRecord r)
    {
        var canonical = AdapterTypeKey.Normalize(r.Protocol);
        var config = new AdapterConfiguration
        {
            InstanceName = r.Id,
            AutoStart = r.Enabled,
        };

        switch (canonical)
        {
            case AdapterTypeKey.OpcUa:
                config.AdapterType = "OpcUa";
                config.Parameters = new JsonObject
                {
                    ["EndpointUrl"] = BuildOpcUaEndpoint(r),
                    ["PublishingIntervalMs"] = r.PollingIntervalMs > 0 ? r.PollingIntervalMs : 500,
                    ["SessionTimeoutMs"] = 30000,
                    ["UseSecurity"] = !string.Equals(r.SecurityPolicy, "None", StringComparison.OrdinalIgnoreCase),
                    ["AcceptUntrustedCertificates"] = _opcUaAcceptUntrusted,
                    ["ReconnectInitialDelayMs"] = 1000,
                    ["ReconnectMaxDelayMs"] = 30000,
                };
                return new OpcUaAdapter(config, _loggerFactory.CreateLogger<OpcUaAdapter>());

            case AdapterTypeKey.Modbus:
                config.AdapterType = "ModbusTcp";
                config.Parameters = new JsonObject
                {
                    ["Host"] = r.Host,
                    ["Port"] = r.Port,
                    ["UnitIdentifier"] = r.SlaveId,
                    ["PollIntervalMs"] = r.PollingIntervalMs > 0 ? r.PollingIntervalMs : 1000,
                };
                return new ModbusTcpAdapter(config, _loggerFactory.CreateLogger<ModbusTcpAdapter>());

            case AdapterTypeKey.Mqtt:
                config.AdapterType = "MqttTest";
                config.Parameters = new JsonObject
                {
                    ["Host"] = r.Host,
                    ["Port"] = r.Port,
                    ["Topic"] = string.IsNullOrWhiteSpace(r.TopicFilter) ? "#" : r.TopicFilter,
                    ["ClientId"] = string.Empty,
                    ["Username"] = string.Empty,
                    ["Password"] = string.Empty,
                };
                return new MqttTestAdapter(config, _loggerFactory.CreateLogger<MqttTestAdapter>());

            case AdapterTypeKey.ModbusRtu:
                config.AdapterType = "ModbusRtu";
                // Seri port yolu Host alanında saklanır (ör. "/dev/ttyUSB0" / "COM3");
                // Port alanı baud hızı olarak yorumlanır. Parity/DataBits/StopBits,
                // adapter_instances şemasında yer almadığından yaygın varsayılanlara ayarlanır.
                config.Parameters = new JsonObject
                {
                    ["PortName"] = string.IsNullOrWhiteSpace(r.Host) ? "/dev/ttyUSB0" : r.Host,
                    ["BaudRate"] = r.Port > 0 ? r.Port : 9600,
                    ["Parity"] = "None",
                    ["DataBits"] = 8,
                    ["StopBits"] = "One",
                    ["UnitIdentifier"] = r.SlaveId,
                    ["PollIntervalMs"] = r.PollingIntervalMs > 0 ? r.PollingIntervalMs : 1000,
                };
                return new ModbusRtuAdapter(config, _loggerFactory.CreateLogger<ModbusRtuAdapter>());

            case AdapterTypeKey.SparkplugB:
                config.AdapterType = "SparkplugB";
                // TopicFilter "grup/düğüm" biçiminde grup ve kenar-düğüm kimliklerini taşır
                // (ör. "EdgeGateway/gateway-01"). Boşsa makul varsayılanlar kullanılır.
                var (group, node) = ParseSparkplugTopic(r.TopicFilter, r.Id);
                config.Parameters = new JsonObject
                {
                    ["BrokerHost"] = r.Host,
                    ["BrokerPort"] = r.Port > 0 ? r.Port : 1883,
                    ["GroupId"] = group,
                    ["EdgeNodeId"] = node,
                    ["Username"] = string.Empty,
                    ["Password"] = string.Empty,
                    ["PublishIntervalMs"] = r.PollingIntervalMs > 0 ? r.PollingIntervalMs : 1000,
                };
                return new SparkplugBAdapter(config, _loggerFactory.CreateLogger<SparkplugBAdapter>());

            default:
                throw new NotSupportedException($"Desteklenmeyen protokol '{r.Protocol}'.");
        }
    }

    /// <summary>
    /// TopicFilter'ı Sparkplug grup/kenar-düğüm kimliklerine çözer. "grup/düğüm"
    /// biçimi beklenir; yalnızca tek parça verilirse düğüm kabul edilir; boşsa
    /// varsayılan grup "EdgeGateway" ve düğüm = örnek kimliği kullanılır.
    /// </summary>
    private static (string Group, string Node) ParseSparkplugTopic(string? topicFilter, string instanceId)
    {
        var t = (topicFilter ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t))
        {
            return ("EdgeGateway", instanceId);
        }
        var slash = t.IndexOf('/');
        if (slash > 0 && slash < t.Length - 1)
        {
            return (t[..slash].Trim(), t[(slash + 1)..].Trim());
        }
        return ("EdgeGateway", t);
    }

    /// <summary>host/port'tan (veya zaten opc.tcp:// içeren host'tan) OPC UA uç noktası kurar.</summary>
    private static string BuildOpcUaEndpoint(AdapterInstanceRecord r)
    {
        if (r.Host.StartsWith("opc.tcp://", StringComparison.OrdinalIgnoreCase))
        {
            return r.Host;
        }
        var port = r.Port > 0 ? r.Port : 4840;
        return $"opc.tcp://{r.Host}:{port}";
    }
}
