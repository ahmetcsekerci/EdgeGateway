using System.Text.Json;
using EdgeGateway.Host.Api;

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
                if (config is not null)
                {
                    return config;
                }
            }
        }
        catch (Exception)
        {
            // Bozuk/okunamayan config dosyası: varsayılan yapılandırmaya dön.
        }

        return new RuntimeConfig();
    }

    /// <summary>Yapılandırmayı dosyaya atomik biçimde yazar.</summary>
    public static void Save(RuntimeConfig config)
    {
        var path = ResolvePath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(config, EdgeJsonContext.Default.RuntimeConfig);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }
}
