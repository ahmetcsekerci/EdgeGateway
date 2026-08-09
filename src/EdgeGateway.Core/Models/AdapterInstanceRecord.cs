namespace EdgeGateway.Core.Models;

/// <summary>
/// Kalıcı bir protokol adaptörü örneği (cihaz/bağlantı) tanımı. Çok-cihazlı
/// mimaride her PLC / Modbus sayacı / MQTT broker'ı ayrı bir kayıt olur.
/// <see cref="Id"/> aynı zamanda etiketlerin <c>AdapterInstance</c> alanıyla
/// eşleşen adaptör kimliğidir (adapter_id).
/// </summary>
public sealed class AdapterInstanceRecord
{
    /// <summary>Benzersiz adaptör kimliği, örn. "modbus-meter-1" (adapter_id).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Görünen ad, örn. "Boiler Room Power Meter".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Protokol: "ModbusTcp" | "OpcUa" | "Mqtt".</summary>
    public string Protocol { get; set; } = string.Empty;

    /// <summary>Hedef ana makine / IP.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Hedef port.</summary>
    public int Port { get; set; }

    /// <summary>Modbus birim (slave) kimliği.</summary>
    public int SlaveId { get; set; } = 1;

    /// <summary>Yoklama aralığı (ms).</summary>
    public int PollingIntervalMs { get; set; } = 1000;

    /// <summary>Açılışta otomatik başlatılsın mı?</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>OPC UA güvenlik politikası: "None" | "Basic256Sha256" vb.</summary>
    public string SecurityPolicy { get; set; } = "None";

    /// <summary>OPC UA kimlik doğrulama modu: "Anonymous" | "User" | "Certificate".</summary>
    public string AuthMode { get; set; } = "Anonymous";

    /// <summary>MQTT konu filtresi (örn. "plant/#").</summary>
    public string TopicFilter { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
