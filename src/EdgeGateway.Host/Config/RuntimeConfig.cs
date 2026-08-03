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
}

