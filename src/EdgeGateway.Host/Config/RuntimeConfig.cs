using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Config;

/// <summary>
/// UI üzerinden okunup değiştirilebilen çalışma zamanı yapılandırması.
/// Deadband canlı uygulanır; MQTT ve Purge ayarları /data/config.json dosyasına
/// kalıcı yazılır ve yeniden başlatma sonrasında uygulanır.
/// </summary>
public sealed class RuntimeConfig : EdgeGateway.Core.Abstractions.IDemoModeSettings
{
    private volatile bool _demoMode;

    /// <summary>Local preference: delete telemetry older than 48 hours without a sync ACK.</summary>
    public bool DemoMode { get => _demoMode; set => _demoMode = value; }

    public double Deadband { get; set; } = 0.5;
    public string MqttHost { get; set; } = "mosquitto";
    public int MqttPort { get; set; } = 1883;
    public string MqttTopic { get; set; } = "sensors/#";

    /// <summary>MQTT istemci kimliği (boş ise adaptör rastgele bir kimlik üretir).</summary>
    public string MqttClientId { get; set; } = string.Empty;

    /// <summary>MQTT broker kullanıcı adı (kimlik doğrulama gerektiren broker'lar için).</summary>
    public string MqttUsername { get; set; } = string.Empty;

    /// <summary>MQTT broker parolası. Diskte AES-GCM ile korunur ve API'de write-only kalır.</summary>
    public string MqttPassword { get; set; } = string.Empty;

    /// <summary>MQTT transport encryption. Production deployments must enable this.</summary>
    public bool MqttUseTls { get; set; }

    /// <summary>Optional PEM/DER CA certificate used to validate a private broker PKI.</summary>
    public string MqttCaCertificatePath { get; set; } = string.Empty;

    /// <summary>Optional PKCS#12 client certificate for mutual TLS.</summary>
    public string MqttClientCertificatePath { get; set; } = string.Empty;

    /// <summary>Write-only password for the PKCS#12 client certificate.</summary>
    public string MqttClientCertificatePassword { get; set; } = string.Empty;

    /// <summary>Expected broker DNS identity. Empty means <see cref="MqttHost"/>.</summary>
    public string MqttTlsTargetHost { get; set; } = string.Empty;

    /// <summary>Require online/offline certificate revocation checks during TLS validation.</summary>
    public bool MqttCheckCertificateRevocation { get; set; } = true;

    public string PurgeCheckInterval { get; set; } = "00:10:00";
    public string PurgeDiskPath { get; set; } = "/data";
    public int PurgeMaxAgeDays { get; set; } = 30;

    // --- Modbus TCP canlı yayın adaptörü ---
    /// <summary>Modbus TCP slave ana makinesi (simülatör: modbus-sim).</summary>
    public string ModbusHost { get; set; } = "modbus-sim";

    /// <summary>Modbus TCP portu (simülatör: 5020).</summary>
    public int ModbusPort { get; set; } = 5020;

    /// <summary>Modbus TCP birim (slave) kimliği.</summary>
    public int ModbusUnitId { get; set; } = 1;

    /// <summary>Modbus yoklama aralığı (ms).</summary>
    public int ModbusPollIntervalMs { get; set; } = 1000;

    /// <summary>Modbus adaptörü açılışta başlatılsın mı?</summary>
    public bool ModbusEnabled { get; set; } = true;

    // --- OPC UA adaptörü ---
    /// <summary>OPC UA uç noktası (örn. opc.tcp://opc-plc:50000).</summary>
    public string OpcUaEndpoint { get; set; } = "opc.tcp://opc-plc:50000";

    /// <summary>Güvenlik politikası: "None" | "Basic256Sha256" | "Aes128Sha256RsaOaep" vb.</summary>
    public string OpcUaSecurityPolicy { get; set; } = "None";

    /// <summary>Kimlik doğrulama modu: "Anonymous" | "User" | "Certificate".</summary>
    public string OpcUaAuthMode { get; set; } = "Anonymous";

    // --- İş emri onay motoru (Phase 5 refinement) ---
    /// <summary>Onay iş akışı etkin mi? Kapalıysa durum değişimleri anındadır.</summary>
    public bool EnableWorkOrderApproval { get; set; }

    /// <summary>Onay yapısı: "RoleBased" | "ManagerBased".</summary>
    public string ApprovalStructure { get; set; } = "RoleBased";

    /// <summary>
    /// RoleBased yapıda onaylamaya yetkili roller (virgülle ayrılmış).
    /// Varsayılan: supervisor, admin.
    /// </summary>
    public string ApprovalRoles { get; set; } = "supervisor,admin";
}
