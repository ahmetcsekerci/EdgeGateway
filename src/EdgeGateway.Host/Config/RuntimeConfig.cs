using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Config;

/// <summary>
/// UI üzerinden okunup değiştirilebilen çalışma zamanı yapılandırması.
/// Deadband canlı uygulanır; MQTT ve Purge ayarları /data/config.json dosyasına
/// kalıcı yazılır ve yeniden başlatma sonrasında uygulanır.
/// </summary>
public sealed class RuntimeConfig
{
    public double Deadband { get; set; } = 0.5;
    public string MqttHost { get; set; } = "mosquitto";
    public int MqttPort { get; set; } = 1883;
    public string MqttTopic { get; set; } = "sensors/#";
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

