namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Protokol adı normalizasyonu. UI ("OPC-UA"), yapılandırma ("OpcUa"),
/// adaptör tipi ("MqttTest") ve etiket alanları ("opc.ua") aynı kanonik
/// anahtara indirgenir; böylece kayıt defteri ve keşif araması tutarlı çalışır.
/// </summary>
public static class AdapterTypeKey
{
    /// <summary>OPC UA kanonik anahtarı.</summary>
    public const string OpcUa = "opcua";

    /// <summary>Modbus TCP kanonik anahtarı.</summary>
    public const string Modbus = "modbus";

    /// <summary>MQTT kanonik anahtarı.</summary>
    public const string Mqtt = "mqtt";

    /// <summary>Modbus RTU (seri/RS-485) kanonik anahtarı.</summary>
    public const string ModbusRtu = "modbusrtu";

    /// <summary>Sparkplug B (MQTT) kanonik anahtarı.</summary>
    public const string SparkplugB = "sparkplugb";

    /// <summary>
    /// Ağ geçidinin varsayılan (tekil) adaptör örnek adları. Keşif sırasında
    /// bulunan etiketlere atanır; <see cref="AdapterTagSynchronizer"/> bu adlarla
    /// etiketleri doğru adaptöre yönlendirir.
    /// </summary>
    public static class Instances
    {
        /// <summary>Varsayılan OPC UA adaptör örneği.</summary>
        public const string OpcUa = "opcua-primary";

        /// <summary>Varsayılan Modbus TCP adaptör örneği.</summary>
        public const string Modbus = "modbus-primary";

        /// <summary>Varsayılan MQTT adaptör örneği.</summary>
        public const string Mqtt = "mqtt-primary";

        /// <summary>Varsayılan Sparkplug B adaptör örneği.</summary>
        public const string SparkplugB = "sparkplugb-primary";
    }

    /// <summary>
    /// Serbest biçimli bir protokol adını kanonik anahtara çevirir.
    /// Harf/rakam dışındaki karakterler atılır ve bilinen eş anlamlılar eşlenir.
    /// </summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        Span<char> buffer = stackalloc char[raw.Length];
        var length = 0;
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buffer[length++] = char.ToLowerInvariant(ch);
            }
        }

        var compact = new string(buffer[..length]);

        return compact switch
        {
            "opcua" or "opc" or "opcuaclient" or "opcuatcp" => OpcUa,
            "modbus" or "modbustcp" or "modbustcpip" => Modbus,
            "modbusrtu" or "modbusserial" or "modbusrs485" or "rtu" => ModbusRtu,
            "sparkplugb" or "sparkplug" or "sparkplugbmqtt" => SparkplugB,
            "mqtt" or "mqtttest" or "mqttclient" => Mqtt,
            _ => compact
        };
    }
}
