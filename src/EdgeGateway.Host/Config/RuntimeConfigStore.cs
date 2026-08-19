using System.Globalization;
using System.Text;
using System.Text.Json;
using EdgeGateway.Host.Api;
using Microsoft.Extensions.Configuration;

namespace EdgeGateway.Host.Config;

/// <summary>
/// Çalışma zamanı yapılandırmasının disk üzerindeki JSON dosyasından
/// okunup yazılmasını sağlayan yardımcı. Yol <c>EDGE_CONFIG_PATH</c> ortam
/// değişkeniyle (varsayılan: <c>/data/config.json</c>) ayarlanabilir.
/// </summary>
public static class RuntimeConfigStore
{
    /// <summary>Yapılandırma dosyasının yolunu çözer.</summary>
    public static string ResolvePath()
    {
        var env = Environment.GetEnvironmentVariable("EDGE_CONFIG_PATH");
        return string.IsNullOrWhiteSpace(env) ? GatewayPaths.DefaultConfigFile : env;
    }

    /// <summary>Yapılandırmayı dosyadan okur; dosya yoksa veya bozuksa varsayılana döner.</summary>
    public static RuntimeConfig Load()
    {
        var path = ResolvePath();
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var config = JsonSerializer.Deserialize(json, EdgeJsonContext.Default.RuntimeConfig);
                if (config is not null) return config;
            }
        }
        catch (Exception)
        {
            // Bozuk/okunamayan config dosyası: varsayılana dön. Startup security
            // validation still owns whether that effective configuration is usable.
        }

        return new RuntimeConfig();
    }

    /// <summary>
    /// Diskteki konfigürasyonu yükler ve normal Program.cs başlangıcıyla aynı
    /// environment/appsettings override kurallarını uygular. Deployment bootstrap
    /// ve normal runtime aynı effective configuration'ı hesaplamak zorundadır.
    /// </summary>
    public static RuntimeConfig LoadEffective(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return ApplyConfiguredOverrides(Load(), configuration);
    }

    /// <summary>
    /// MQTT / Modbus / OPC UA target-side overrides'larını verilen config üzerine
    /// uygular. Metot aynı nesneyi döndürür; secret değerlerine dokunmaz.
    /// </summary>
    public static RuntimeConfig ApplyConfiguredOverrides(RuntimeConfig config, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(configuration);

        var mqttHost = configuration["MQTT:Host"];
        if (!string.IsNullOrWhiteSpace(mqttHost)) config.MqttHost = mqttHost;

        if (int.TryParse(configuration["MQTT:Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mqttPort)
            && mqttPort is > 0 and <= 65535)
            config.MqttPort = mqttPort;

        var mqttTopic = configuration["MQTT:Topic"];
        if (!string.IsNullOrWhiteSpace(mqttTopic)) config.MqttTopic = mqttTopic;

        var modbusHost = configuration["Modbus:Host"];
        if (!string.IsNullOrWhiteSpace(modbusHost)) config.ModbusHost = modbusHost;

        if (int.TryParse(configuration["Modbus:Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var modbusPort)
            && modbusPort is > 0 and <= 65535)
            config.ModbusPort = modbusPort;

        if (int.TryParse(configuration["Modbus:UnitId"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var modbusUnit)
            && modbusUnit is >= 0 and <= 255)
            config.ModbusUnitId = modbusUnit;

        if (bool.TryParse(configuration["Modbus:Enabled"], out var modbusEnabled))
            config.ModbusEnabled = modbusEnabled;

        var opcUaEndpoint = configuration["OpcUa:DefaultEndpoint"];
        if (!string.IsNullOrWhiteSpace(opcUaEndpoint)) config.OpcUaEndpoint = opcUaEndpoint;

        return config;
    }

    /// <summary>Yapılandırmayı dosyaya atomik biçimde yazar.</summary>
    public static void Save(RuntimeConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SaveToPath(config, ResolvePath());
    }

    /// <summary>Belirtilen hedefe yapılandırmayı atomik biçimde yazar.</summary>
    public static void SaveToPath(RuntimeConfig config, string path)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(config, EdgeJsonContext.Default.RuntimeConfig);
        var temp = path + ".tmp";
        try
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>RuntimeConfig'in source-generated JSON contract ile bağımsız kopyasını üretir.</summary>
    public static RuntimeConfig Clone(RuntimeConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var json = JsonSerializer.Serialize(config, EdgeJsonContext.Default.RuntimeConfig);
        return JsonSerializer.Deserialize(json, EdgeJsonContext.Default.RuntimeConfig)
            ?? throw new InvalidOperationException("Runtime configuration could not be cloned.");
    }

    /// <summary>
    /// DI container'a daha önce instance olarak eklenmiş RuntimeConfig nesnesini yeni
    /// effective değerlerle yerinde günceller. Böylece restart-bound activation aynı
    /// process açılışında ikinci bir restart gerektirmeden yeni config'i kullanır.
    /// </summary>
    public static void CopyFrom(RuntimeConfig destination, RuntimeConfig source)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(source);

        destination.Deadband = source.Deadband;
        destination.MqttHost = source.MqttHost;
        destination.MqttPort = source.MqttPort;
        destination.MqttTopic = source.MqttTopic;
        destination.MqttClientId = source.MqttClientId;
        destination.MqttUsername = source.MqttUsername;
        destination.MqttPassword = source.MqttPassword;
        destination.PurgeCheckInterval = source.PurgeCheckInterval;
        destination.PurgeDiskPath = source.PurgeDiskPath;
        destination.PurgeMaxAgeDays = source.PurgeMaxAgeDays;
        destination.ModbusHost = source.ModbusHost;
        destination.ModbusPort = source.ModbusPort;
        destination.ModbusUnitId = source.ModbusUnitId;
        destination.ModbusPollIntervalMs = source.ModbusPollIntervalMs;
        destination.ModbusEnabled = source.ModbusEnabled;
        destination.OpcUaEndpoint = source.OpcUaEndpoint;
        destination.OpcUaSecurityPolicy = source.OpcUaSecurityPolicy;
        destination.OpcUaAuthMode = source.OpcUaAuthMode;
        destination.EnableWorkOrderApproval = source.EnableWorkOrderApproval;
        destination.ApprovalStructure = source.ApprovalStructure;
        destination.ApprovalRoles = source.ApprovalRoles;
    }
}
