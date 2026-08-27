using System.Globalization;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Connectivity;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Test/ornek MQTT protokol adaptoru: bir MQTT broker'a abone olur, gelen
/// payload'lari sayisal deger olarak cozumleyip veri hattina
/// (<see cref="ChannelWriter{TagValue}"/>) <see cref="TagValue"/> olarak iletir.
/// Uretimde sektore ozel adaptorler bu sozlesmeyi izleyerek benzer sekilde veri uretir.
/// </summary>
public sealed class MqttTestAdapter : IProtocolAdapter, IAdapterOutageDiagnostics
{
    private readonly ILogger<MqttTestAdapter> _logger;

    private IMqttClient? _client;
    private ChannelWriter<TagValue>? _output;
    private long _successfulReadCount;
    private long _failedReadCount;
    private CancellationTokenSource? _connectionCts;
    public RetryFailureState OutageDiagnostics { get; } = new();

    // Baglanti parametreleri (Configuration.Parameters > env vars fallback)
    private string _brokerHost = "mosquitto";
    private int _brokerPort = 1883;
    private string _subscribeTopic = "sensors/#";
    private string _clientId = string.Empty;
    private string _username = string.Empty;
    private string _password = string.Empty;
    private bool _useTls;
    private string _caCertificatePath = string.Empty;
    private string _clientCertificatePath = string.Empty;
    private string _clientCertificatePassword = string.Empty;
    private string _tlsTargetHost = string.Empty;
    private bool _checkCertificateRevocation = true;

    public MqttTestAdapter(AdapterConfiguration configuration, ILogger<MqttTestAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    // -------- IProtocolAdapter --------

    public string InstanceName => Configuration.InstanceName;
    public string AdapterType => "MqttTest";
    public AdapterHealth Health { get; private set; } = AdapterHealth.Stopped;
    public DateTime? LastSuccessfulRead { get; private set; }
    public long SuccessfulReadCount => Interlocked.Read(ref _successfulReadCount);
    public long FailedReadCount => Interlocked.Read(ref _failedReadCount);
    public AdapterConfiguration Configuration { get; }

    // -------- Yasam dongusu --------

    public Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default)
    {
        _output = output;

        var factory = new MqttFactory();
        _client = factory.CreateMqttClient();

        var options = BuildClientOptions();

        _client.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;

        // Baglanti ve abonelik arka planda kurulur; hata durumunda yeniden denenir.
        _connectionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = Task.Run(() => ConnectAndSubscribeAsync(options, _connectionCts.Token), _connectionCts.Token);

        Health = AdapterHealth.Healthy;
        _logger.LogInformation(
            "MqttTestAdapter baslatildi: {Host}:{Port}, topic={Topic}",
            _brokerHost, _brokerPort, _subscribeTopic);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        try { _connectionCts?.Cancel(); } catch { /* yut */ }

        if (_client is not null)
        {
            _client.ApplicationMessageReceivedAsync -= OnMessageReceivedAsync;
            try { _client.Dispose(); } catch { /* yut */ }
            _client = null;
        }

        _connectionCts?.Dispose();
        _connectionCts = null;
        _output = null;
        Health = AdapterHealth.Stopped;

        return Task.CompletedTask;
    }

    public Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        // Güncel parametreleri (Host/Port/Topic/ClientId/kimlik) yeniden oku — "Kaydet & Uygula"
        // ve "Zorla Yeniden Bağlan" bu yolla yeni ayarları çalışan örneğe uygular.
        ParseParameters(Configuration.Parameters);

        // Mevcut bağlantı döngüsünü durdur ve soketi kapat — açık ayar değişiklikleri
        // (ör. yeni broker IP'si) için taze bir bağlantı zorunludur.
        try { _connectionCts?.Cancel(); } catch { /* yut */ }
        _connectionCts?.Dispose();
        _connectionCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var factory = new MqttFactory();
        if (_client is not null)
        {
            _client.ApplicationMessageReceivedAsync -= OnMessageReceivedAsync;
            try { _client.Dispose(); } catch { /* yut */ }
        }
        _client = factory.CreateMqttClient();
        _client.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;

        var options = BuildClientOptions();

        _ = Task.Run(() => ConnectAndSubscribeAsync(options, _connectionCts.Token), _connectionCts.Token);
        _logger.LogInformation(
            "MqttTestAdapter '{Name}' yeniden baglanma baslatildi: {Host}:{Port}",
            InstanceName, _brokerHost, _brokerPort);

        return Task.CompletedTask;
    }

    /// <summary>Güncel parametrelerden MQTT istemci seçeneklerini kurar (StartAsync + ReconnectAsync ortak).</summary>
    private MqttClientOptions BuildClientOptions()
    {
        var clientId = string.IsNullOrWhiteSpace(_clientId)
            ? $"edge-gateway-{Guid.NewGuid():N}"
            : _clientId;

        var builder = new MqttClientOptionsBuilder()
            .WithTcpServer(_brokerHost, _brokerPort)
            .WithClientId(clientId)
            .WithCleanSession()
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30));

        // Kimlik doğrulama yalnızca kullanıcı adı verildiğinde uygulanır (anonim broker'lar için boş bırakılır).
        if (!string.IsNullOrWhiteSpace(_username))
        {
            builder = builder.WithCredentials(_username, _password);
        }

        if (_useTls)
        {
            MqttTlsSecurity.Configure(builder, _brokerHost, _caCertificatePath,
                _clientCertificatePath, _clientCertificatePassword, _tlsTargetHost,
                _checkCertificateRevocation);
        }

        return builder.Build();
    }

    internal static bool ValidateBrokerCertificate(
        X509Certificate? certificate,
        System.Net.Security.SslPolicyErrors policyErrors,
        X509Certificate2? customRoot,
        bool checkRevocation)
        => MqttTlsSecurity.ValidateBrokerCertificate(certificate, policyErrors, customRoot, checkRevocation);

    private static X509Certificate2? LoadCertificate(
        string path,
        bool requirePrivateKey,
        string purpose) => LoadCertificate(path, null, requirePrivateKey, purpose);

    private static X509Certificate2? LoadCertificate(
        string path,
        string? password,
        bool requirePrivateKey,
        string purpose)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new InvalidDataException($"MQTT TLS {purpose} certificate does not exist: {fullPath}");

        var certificate = new X509Certificate2(
            fullPath,
            password,
            X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable);
        if (DateTimeOffset.UtcNow < certificate.NotBefore.ToUniversalTime()
            || DateTimeOffset.UtcNow > certificate.NotAfter.ToUniversalTime())
            throw new InvalidDataException($"MQTT TLS {purpose} certificate is not currently valid.");
        if (requirePrivateKey && !certificate.HasPrivateKey)
            throw new InvalidDataException("MQTT TLS client certificate must include a private key.");
        return certificate;
    }

    public Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        // MQTT adapteri topic uzerinden esnek calistigi icin TagDefinition listesini
        // dogrudan kullanmaz. Gerekirse topic guncellenebilir.
        if (tags.Count > 0)
        {
            _logger.LogInformation("MqttTestAdapter '{Name}' etiket eslemeleri guncellendi ({Count}). Konu: {Topic}",
                InstanceName, tags.Count, _subscribeTopic);
        }
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    // -------- Ozel metotlar --------

    private void ParseParameters(System.Text.Json.Nodes.JsonObject? parameters)
    {
        // Once environment variable fallback
        _brokerHost = Environment.GetEnvironmentVariable("MQTT__Host") ?? "mosquitto";
        _brokerPort = int.TryParse(Environment.GetEnvironmentVariable("MQTT__Port"), out var p) ? p : 1883;
        _subscribeTopic = Environment.GetEnvironmentVariable("MQTT__Topic") ?? "sensors/#";
        _useTls = bool.TryParse(Environment.GetEnvironmentVariable("MQTT__UseTls"), out var useTls) && useTls;
        _caCertificatePath = Environment.GetEnvironmentVariable("MQTT__CaCertificatePath") ?? string.Empty;
        _clientCertificatePath = Environment.GetEnvironmentVariable("MQTT__ClientCertificatePath") ?? string.Empty;
        _clientCertificatePassword = Environment.GetEnvironmentVariable("MQTT__ClientCertificatePassword") ?? string.Empty;
        _tlsTargetHost = Environment.GetEnvironmentVariable("MQTT__TlsTargetHost") ?? string.Empty;
        _checkCertificateRevocation = !bool.TryParse(
            Environment.GetEnvironmentVariable("MQTT__CheckCertificateRevocation"), out var checkRevocation)
            || checkRevocation;

        if (parameters is null) return;

        if (parameters.TryGetPropertyValue("Host", out var hostNode) && hostNode is not null)
            _brokerHost = hostNode.GetValue<string>() ?? _brokerHost;
        if (parameters.TryGetPropertyValue("Port", out var portNode) && portNode is not null)
            _brokerPort = portNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("Topic", out var topicNode) && topicNode is not null)
            _subscribeTopic = topicNode.GetValue<string>() ?? _subscribeTopic;
        if (parameters.TryGetPropertyValue("ClientId", out var cidNode) && cidNode is not null)
            _clientId = cidNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("Username", out var userNode) && userNode is not null)
            _username = userNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("Password", out var pwNode) && pwNode is not null)
            _password = pwNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("UseTls", out var tlsNode) && tlsNode is not null)
            _useTls = tlsNode.GetValue<bool>();
        if (parameters.TryGetPropertyValue("CaCertificatePath", out var caNode) && caNode is not null)
            _caCertificatePath = caNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("ClientCertificatePath", out var certNode) && certNode is not null)
            _clientCertificatePath = certNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("ClientCertificatePassword", out var certPasswordNode) && certPasswordNode is not null)
            _clientCertificatePassword = certPasswordNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("TlsTargetHost", out var targetNode) && targetNode is not null)
            _tlsTargetHost = targetNode.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("CheckCertificateRevocation", out var revocationNode) && revocationNode is not null)
            _checkCertificateRevocation = revocationNode.GetValue<bool>();
    }

    private async Task ConnectAndSubscribeAsync(MqttClientOptions options, CancellationToken cancellationToken)
    {
        var failureState = OutageDiagnostics;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (_client is null)
                {
                    return;
                }

                if (!_client.IsConnected)
                {
                    await _client.ConnectAsync(options, cancellationToken);
                    _logger.LogInformation("MqttTestAdapter mosquitto'ya baglandi.");
                }

                await _client.SubscribeAsync(
                    new MqttTopicFilterBuilder()
                        .WithTopic(_subscribeTopic)
                        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                        .Build(),
                    cancellationToken);
                _logger.LogInformation("MqttTestAdapter abone oldu: {Topic}", _subscribeTopic);

                Health = AdapterHealth.Healthy;
                if (failureState.EnterHealthy())
                    _logger.LogInformation("MQTT bağlantısı yeniden sağlandı.");

                // Baglanti kopana kadar bekle; koparsa dongu basa doner ve yeniden baglanir.
                while (!cancellationToken.IsCancellationRequested && _client.IsConnected)
                {
                    await Task.Delay(2000, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Health = AdapterHealth.Degraded;
                if (failureState.EnterFailure(ex.Message))
                    _logger.LogWarning("MQTT kullanılamıyor; arka planda yeniden denenecek. Outage={OutageCount}, attempt={Attempt}, lastFailure={LastFailure}, error={Error}",
                        failureState.OutageCount, failureState.AttemptCount, failureState.LastFailureAt, failureState.LastError);
                else
                    _logger.LogDebug("MQTT hâlâ kullanılamıyor; attempt={Attempt}, lastFailure={LastFailure}.", failureState.AttemptCount, failureState.LastFailureAt);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private Task OnMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs args)
    {
        try
        {
            if (_output is null)
            {
                return Task.CompletedTask;
            }

            var topic = args.ApplicationMessage.Topic;
            var payload = args.ApplicationMessage.PayloadSegment;
            var text = payload.Count == 0 ? string.Empty : Encoding.UTF8.GetString(payload);

            // Payload formati: yalnizca sayisal deger (orn. "25.5") ya da "deger=25.5".
            if (!TryParseValue(text, out var value))
            {
                _logger.LogDebug("MQTT mesaji sayisal deger icermiyor, atlandi. Topic={Topic}, Payload={Payload}", topic, text);
                return Task.CompletedTask;
            }

            var tagValue = new TagValue(topic, DateTimeOffset.UtcNow, value, Quality.Good);
            if (!_output.TryWrite(tagValue))
            {
                Interlocked.Increment(ref _failedReadCount);
                _logger.LogWarning("Veri hatti dolu; mesaj atlandi. Topic={Topic}", topic);
            }
            else
            {
                Interlocked.Increment(ref _successfulReadCount);
                LastSuccessfulRead = DateTime.UtcNow;
                _logger.LogDebug("MQTT mesaji hatta iletildi. TagId={TagId}, Value={Value}", topic, value);
            }
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedReadCount);
            _logger.LogError(ex, "MQTT mesaji islenirken hata olustu.");
        }

        return Task.CompletedTask;
    }

    private static bool TryParseValue(string text, out double value)
    {
        value = 0;
        var candidate = text.Trim();
        if (candidate.Length == 0) return false;

        // JSON telemetri yükü (örn. {"value": 12.5, "unit": "bar"}) — sayısal "value"
        // alanı (yoksa ilk sayısal alan) çıkarılır. Sparkplug B tarzı JSON konuları böyle gelir.
        if (candidate[0] == '{')
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(candidate);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return false;

                if (doc.RootElement.TryGetProperty("value", out var v)
                    && v.ValueKind == System.Text.Json.JsonValueKind.Number)
                {
                    value = v.GetDouble();
                    return true;
                }
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.Number)
                    {
                        value = prop.Value.GetDouble();
                        return true;
                    }
                }
                return false;
            }
            catch (System.Text.Json.JsonException)
            {
                return false;
            }
        }

        var eq = candidate.IndexOf('=');
        if (eq >= 0)
        {
            candidate = candidate[(eq + 1)..];
        }

        return double.TryParse(candidate.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
