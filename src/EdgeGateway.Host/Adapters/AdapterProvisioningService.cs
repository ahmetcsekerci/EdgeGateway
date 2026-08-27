using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using EdgeGateway.Host.Config;
using EdgeGateway.Host.Workers;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Adaptör sağlama (provisioning) ve tanılama servisi. Bağlantı testleri (TCP probe),
/// çalışan adaptörlere yeni yapılandırmayı uygulama ("Kaydet &amp; Uygula") ve tek bir
/// adaptörü yeniden başlatma ("Zorla Yeniden Bağlan") işlemlerini yürütür.
///
/// Tümü <see cref="ProtocolAdapterRegistry"/> üzerinden çalışır; ağ geçidini veya
/// diğer adaptörleri yeniden başlatmadan yalnızca hedeflenen soketi tazeler.
/// </summary>
public sealed class AdapterProvisioningService
{
    private readonly ProtocolAdapterRegistry _registry;
    private readonly RuntimeConfig _config;
    private readonly IngestionWorker _ingestion;
    private readonly ILogger<AdapterProvisioningService> _logger;

    public AdapterProvisioningService(
        ProtocolAdapterRegistry registry,
        RuntimeConfig config,
        IngestionWorker ingestion,
        ILogger<AdapterProvisioningService> logger)
    {
        _registry = registry;
        _config = config;
        _ingestion = ingestion;
        _logger = logger;
    }

    /// <summary>
    /// Verilen host:port hedefine ham bir TCP bağlantı denemesi yapar (gerçek probe).
    /// Protokolden bağımsız erişilebilirlik testi — güvenlik duvarı / DNS / port sorunlarını
    /// anında ortaya çıkarır.
    /// </summary>
    public async Task<AdapterTestResult> TestConnectionAsync(string? protocol, string? host, int port, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new AdapterTestResult { Success = false, Message = "Host boş olamaz." };
        }

        if (port is < 1 or > 65535)
        {
            return new AdapterTestResult { Success = false, Message = "Port 1 ile 65535 arasında olmalıdır." };
        }

        var sw = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            await client.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            var label = string.IsNullOrWhiteSpace(protocol) ? "TCP" : protocol.ToUpperInvariant();
            return new AdapterTestResult
            {
                Success = true,
                Message = $"{label} bağlantısı başarılı: {host}:{port} ({sw.ElapsedMilliseconds} ms).",
                LatencyMs = sw.ElapsedMilliseconds
            };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            return new AdapterTestResult
            {
                Success = false,
                Message = $"{host}:{port} bağlantısı 4 sn içinde zaman aşımına uğradı.",
                LatencyMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new AdapterTestResult
            {
                Success = false,
                Message = $"{host}:{port} bağlanılamadı — {ex.Message}",
                LatencyMs = sw.ElapsedMilliseconds
            };
        }
    }

    /// <summary>
    /// Güncel <see cref="RuntimeConfig"/> değerlerini yönetilen adaptörlerin
    /// (Modbus / MQTT / OPC UA) parametrelerine yazar ve her birini yeniden bağlar.
    /// Yeniden bağlanma yalnızca hedef adaptörün soketini tazeler; diğer adaptörler ve
    /// aktif web oturumları etkilenmez.
    /// </summary>
    public async Task<AdapterApplyResult> ApplyAsync(CancellationToken ct)
    {
        var applied = new List<string>();

        // Modbus TCP
        var modbus = _registry.Get(AdapterTypeKey.Instances.Modbus);
        if (modbus is not null)
        {
            modbus.Configuration.Parameters = new JsonObject
            {
                ["Host"] = _config.ModbusHost,
                ["Port"] = _config.ModbusPort,
                ["UnitIdentifier"] = _config.ModbusUnitId,
                ["PollIntervalMs"] = _config.ModbusPollIntervalMs
            };
            await ReapplyAsync(modbus, ct).ConfigureAwait(false);
            applied.Add(modbus.Configuration.InstanceName);
        }

        // MQTT
        var mqtt = _registry.Get(AdapterTypeKey.Instances.Mqtt);
        if (mqtt is not null)
        {
            mqtt.Configuration.Parameters = new JsonObject
            {
                ["Host"] = _config.MqttHost,
                ["Port"] = _config.MqttPort,
                ["Topic"] = _config.MqttTopic,
                ["ClientId"] = _config.MqttClientId,
                ["Username"] = _config.MqttUsername,
                ["Password"] = _config.MqttPassword,
                ["UseTls"] = _config.MqttUseTls,
                ["CaCertificatePath"] = _config.MqttCaCertificatePath,
                ["ClientCertificatePath"] = _config.MqttClientCertificatePath,
                ["ClientCertificatePassword"] = _config.MqttClientCertificatePassword,
                ["TlsTargetHost"] = _config.MqttTlsTargetHost,
                ["CheckCertificateRevocation"] = _config.MqttCheckCertificateRevocation
            };
            await ReapplyAsync(mqtt, ct).ConfigureAwait(false);
            applied.Add(mqtt.Configuration.InstanceName);
        }

        // OPC UA
        var opcua = _registry.Get(AdapterTypeKey.Instances.OpcUa);
        if (opcua is not null)
        {
            var useSecurity = !string.Equals(_config.OpcUaSecurityPolicy, "None", StringComparison.OrdinalIgnoreCase);
            var existing = opcua.Configuration.Parameters ?? new JsonObject();
            existing["EndpointUrl"] = _config.OpcUaEndpoint;
            existing["UseSecurity"] = useSecurity;
            opcua.Configuration.Parameters = existing;
            await ReapplyAsync(opcua, ct).ConfigureAwait(false);
            applied.Add(opcua.Configuration.InstanceName);
        }

        var message = applied.Count == 0
            ? "Uygulanacak yönetilen adaptör bulunamadı."
            : $"{applied.Count} adaptör yeniden yapılandırıldı: {string.Join(", ", applied)}";

        _logger.LogInformation("Adaptör yapılandırması uygulandı — {Message}", message);
        return new AdapterApplyResult { Applied = applied.Count, Message = message };
    }

    /// <summary>
    /// Tek bir adaptörü örnek adına göre yeniden başlatır (soket/sürücü yeniden kurulur).
    /// Adaptör bulunamazsa <c>null</c> döner.
    /// </summary>
    public async Task<AdapterReconnectResult?> ReconnectAsync(string instanceName, CancellationToken ct)
    {
        var entry = _registry.Get(instanceName);
        if (entry is null)
        {
            return null;
        }

        await ReapplyAsync(entry, ct).ConfigureAwait(false);
        return new AdapterReconnectResult
        {
            Instance = entry.Configuration.InstanceName,
            Health = entry.Adapter.Health.ToString()
        };
    }

    /// <summary>
    /// Adaptörü yeniden bağlar. Hiç başlatılmamış (Stopped) bir adaptör için önce veri
    /// hattına bağlayarak başlatır; aksi halde mevcut soketi tazeler.
    /// </summary>
    private async Task ReapplyAsync(RegisteredAdapter entry, CancellationToken ct)
    {
        try
        {
            if (entry.Adapter.Health == EdgeGateway.Core.Abstractions.AdapterHealth.Stopped)
            {
                await entry.Adapter.StartAsync(_ingestion.Writer, ct).ConfigureAwait(false);
            }
            else
            {
                await entry.Adapter.ReconnectAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // Bağlantı hatası ağ geçidini çökertmez — adaptör Degraded/Faulted olarak raporlanır.
            _logger.LogWarning(ex,
                "Adaptör '{Name}' yeniden bağlanma sırasında hata (durum sağlık tablosuna yansır).",
                entry.Configuration.InstanceName);
        }
    }
}

// ─────────────────────────────────────────── DTO'lar

/// <summary>POST /api/adapters/test isteği.</summary>
public sealed class AdapterTestRequest
{
    public string? Protocol { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; }
}

/// <summary>Bağlantı testi sonucu.</summary>
public sealed class AdapterTestResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public long LatencyMs { get; set; }
}

/// <summary>"Kaydet &amp; Uygula" sonucu.</summary>
public sealed class AdapterApplyResult
{
    public int Applied { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>"Zorla Yeniden Bağlan" sonucu.</summary>
public sealed class AdapterReconnectResult
{
    public string Instance { get; set; } = string.Empty;
    public string Health { get; set; } = string.Empty;
}
