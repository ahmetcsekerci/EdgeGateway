using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Tam özellikli OPC UA istemci adaptörü.
/// Gerçek zamanlı node abonelikleri, otomatik yeniden bağlanma (exponential backoff),
/// güvenli uç noktalar (opc.tcp://) ve özel sertifika yönetimi.
/// </summary>
public sealed class OpcUaAdapter : IProtocolAdapter
{
    private readonly ILogger<OpcUaAdapter> _logger;

    // Bağlantı parametreleri (AdapterConfiguration.Parameters içinden çözülür)
    private string _endpointUrl = "opc.tcp://127.0.0.1:4840";
    private int _sessionTimeoutMs = 30000;
    private int _reconnectInitialDelayMs = 500;
    private int _reconnectMaxDelayMs = 30000;
    private double _reconnectBackoffMultiplier = 2.0;
    private bool _useSecurity = false;
    private string? _username;
    private string? _password;
    private int _publishingIntervalMs = 500;
    private int _keepAliveCount = 10;

    // Bağlantı durumu
    private Session? _session;
    private Subscription? _subscription;
    private ApplicationInstance? _application;
    private ChannelWriter<TagValue>? _output;
    private CancellationTokenSource? _reconnectCts;
    private Task? _reconnectTask;
    private int _isReconnecting;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);

    // Eşlenmiş etiket listesi
    private IReadOnlyList<TagDefinition> _tags = Array.Empty<TagDefinition>();
    private readonly Dictionary<uint, string> _clientHandleToTagId = new();

    // Interlocked sayaçlar
    private long _successfulReadCount;
    private long _failedReadCount;

    public OpcUaAdapter(AdapterConfiguration configuration, ILogger<OpcUaAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    // -------- IProtocolAdapter --------

    public string InstanceName => Configuration.InstanceName;
    public string AdapterType => "OpcUa";
    public AdapterHealth Health { get; private set; } = AdapterHealth.Stopped;
    public DateTime? LastSuccessfulRead { get; private set; }
    public long SuccessfulReadCount => Interlocked.Read(ref _successfulReadCount);
    public long FailedReadCount => Interlocked.Read(ref _failedReadCount);
    public AdapterConfiguration Configuration { get; }

    // -------- Yaşam döngüsü --------

    public async Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default)
    {
        _output = output;

        var cfgTags = Configuration.Tags;
        _tags = cfgTags is not null ? new List<TagDefinition>(cfgTags).AsReadOnly() : Array.Empty<TagDefinition>();

        await ConnectAndSubscribeAsync(cancellationToken);

        _logger.LogInformation(
            "OpcUa '{Name}' başlatıldı: {Endpoint}, {TagCount} etiket abone edildi.",
            InstanceName, _endpointUrl, _tags.Count);
    }

    public async Task StopAsync()
    {
        CancelReconnect();

        await _sessionLock.WaitAsync();
        try
        {
            await RemoveSubscriptionAsync();

            if (_session is not null)
            {
                _session.KeepAlive -= OnSessionKeepAlive;
                _session.SessionClosing -= OnSessionClosing;
                _session.Close();
                _session.Dispose();
                _session = null;
            }

            if (_application is not null)
            {
                _application.Stop();
                _application = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OpcUa '{Name}' durdurulurken hata oluştu.", InstanceName);
        }
        finally
        {
            _sessionLock.Release();
        }

        Health = AdapterHealth.Stopped;
        _output = null;

        _logger.LogInformation("OpcUa '{Name}' durduruldu.", InstanceName);
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0)
        {
            _logger.LogDebug("OpcUa '{Name}' yeniden bağlanma zaten devam ediyor.", InstanceName);
            return;
        }

        try
        {
            await _sessionLock.WaitAsync(cancellationToken);
            try
            {
                _logger.LogInformation("OpcUa '{Name}' yeniden bağlanma başlatılıyor...", InstanceName);

                await RemoveSubscriptionAsync();

                if (_session is not null)
                {
                    _session.KeepAlive -= OnSessionKeepAlive;
                    _session.SessionClosing -= OnSessionClosing;
                    _session.Close();
                    _session.Dispose();
                    _session = null;
                }
            }
            finally
            {
                _sessionLock.Release();
            }

            await ConnectAndSubscribeAsync(cancellationToken);
            _logger.LogInformation("OpcUa '{Name}' yeniden bağlanma başarılı.", InstanceName);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("OpcUa '{Name}' yeniden bağlanma iptal edildi.", InstanceName);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "OpcUa '{Name}' yeniden bağlanma başarısız.", InstanceName);
        }
        finally
        {
            Interlocked.Exchange(ref _isReconnecting, 0);
        }
    }

    public Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        _tags = tags;
        CancelReconnect();

        TriggerReconnectAsync(CancellationToken.None);
        _logger.LogInformation("OpcUa '{Name}' etiket eşlemeleri güncellendi ({Count} etiket).", InstanceName, _tags.Count);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _sessionLock.Dispose();
    }

    // -------- Bağlantı & Abonelik --------

    private async Task ConnectAndSubscribeAsync(CancellationToken ct)
    {
        await _sessionLock.WaitAsync(ct);
        try
        {
            var appConfig = new ApplicationConfiguration
            {
                ApplicationName = $"EdgeGateway-OpcUa-{InstanceName}",
                ApplicationUri = $"urn:edgegateway:opcua:{InstanceName}",
                ApplicationType = ApplicationType.Client,
                SecurityConfiguration = new SecurityConfiguration
                {
                    ApplicationCertificate = new CertificateIdentifier
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = $"/data/certificates/{InstanceName}/own",
                        SubjectName = $"CN=EdgeGateway-{InstanceName},O=EdgeGateway,C=DE"
                    },
                    TrustedPeerCertificates = new CertificateTrustList
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = $"/data/certificates/{InstanceName}/trusted"
                    },
                    AutoAcceptUntrustedCertificates = true,
                    RejectSHA1SignedCertificates = false,
                    AddAppCertToTrustedStore = true
                },
                TransportConfigurations = new TransportConfigurationCollection(),
                TransportQuotas = new TransportQuotas { OperationTimeout = _sessionTimeoutMs },
                ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = _sessionTimeoutMs }
            };

            await appConfig.Validate(ApplicationType.Client).ConfigureAwait(false);

            // Auto-accept all server certificates (dev/test mode)
            appConfig.CertificateValidator.CertificateValidation += (validator, e) =>
            {
                _logger.LogDebug(
                    "OpcUa '{Name}': Otomatik sertifika kabulü — {Endpoint}, subject: {Subject}",
                    InstanceName, _endpointUrl, e.Certificate?.Subject ?? "(bilinmiyor)");
                e.Accept = true;
            };

            var application = new ApplicationInstance(appConfig);

            // İstemci sertifikasını otomatik oluştur (2048-bit RSA, Basic256Sha256 için gerekli)
            bool hasAppCertificate;
            try
            {
                hasAppCertificate = await application.CheckApplicationInstanceCertificate(false, 2048)
                    .ConfigureAwait(false);

                if (!hasAppCertificate)
                {
                    _logger.LogWarning(
                        "OpcUa '{Name}': İstemci sertifikası oluşturulamadı. Bağlantı denenecek.",
                        InstanceName);
                }
                else
                {
                    _logger.LogInformation(
                        "OpcUa '{Name}': İstemci sertifikası hazır (2048-bit).",
                        InstanceName);
                }
            }
            catch (Exception certEx)
            {
                _logger.LogWarning(certEx,
                    "OpcUa '{Name}': Sertifika işlemi başarısız, güvenliksiz devam ediliyor.",
                    InstanceName);
                hasAppCertificate = false;
            }

            _application = application;

            // Robust endpoint seçimi: None → Basic256Sha256 → Basic128Rsa15
            var configuredEndpoint = SelectBestEndpoint(appConfig);
            if (configuredEndpoint is null)
            {
                throw new InvalidOperationException(
                    $"OPC UA '{InstanceName}': Uygun uç nokta bulunamadı ({_endpointUrl})");
            }

            UserIdentity userIdentity = _username is not null
                ? new UserIdentity(_username, _password ?? string.Empty)
                : new UserIdentity(new AnonymousIdentityToken());

            _session = await Session.Create(
                appConfig,
                configuredEndpoint,
                false,
                false,
                appConfig.ApplicationName,
                (uint)_sessionTimeoutMs,
                userIdentity,
                null).ConfigureAwait(false);

            _session.KeepAlive += OnSessionKeepAlive;
            _session.SessionClosing += OnSessionClosing;

            await CreateSubscriptionAsync(ct).ConfigureAwait(false);
            Health = AdapterHealth.Healthy;
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "OpcUa '{Name}' bağlantı / abonelik hatası: {Endpoint}", InstanceName, _endpointUrl);
            throw;
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private async Task CreateSubscriptionAsync(CancellationToken ct)
    {
        if (_session is null) return;

        await RemoveSubscriptionAsync().ConfigureAwait(false);

        _subscription = new Subscription(_session.DefaultSubscription)
        {
            PublishingInterval = _publishingIntervalMs,
            KeepAliveCount = (uint)_keepAliveCount,
            LifetimeCount = (uint)(_keepAliveCount * 2),
            PublishingEnabled = true,
        };

        _clientHandleToTagId.Clear();

        var monitoredItems = new List<MonitoredItem>();
        uint clientHandle = 0;

        foreach (var tag in _tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Address)) continue;

            clientHandle++;
            _clientHandleToTagId[clientHandle] = tag.TagId;

            var item = new MonitoredItem
            {
                DisplayName = tag.Name ?? tag.TagId,
                StartNodeId = new NodeId(tag.Address),
                AttributeId = Attributes.Value,
                SamplingInterval = _publishingIntervalMs,
                QueueSize = 1,
                DiscardOldest = true,
            };

            item.Notification += OnMonitoredItemNotification;
            monitoredItems.Add(item);
        }

        if (monitoredItems.Count > 0)
        {
            _subscription.AddItems(monitoredItems);
        }

        _session.AddSubscription(_subscription);
        _subscription.Create();

        _logger.LogInformation(
            "OpcUa '{Name}' abonelik oluşturuldu: {ItemCount} öğe, yayın aralığı {Interval}ms.",
            InstanceName, monitoredItems.Count, _publishingIntervalMs);
    }

    private async Task RemoveSubscriptionAsync()
    {
        if (_subscription is not null && _session is not null)
        {
            try
            {
                _subscription.Delete(true);
                _session.RemoveSubscription(_subscription);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpcUa '{Name}' abonelik kaldırma hatası.", InstanceName);
            }
            finally
            {
                _subscription?.Dispose();
                _subscription = null;
            }
        }

        await Task.CompletedTask;
    }

    // -------- Callback'ler --------

    private void OnMonitoredItemNotification(MonitoredItem item, MonitoredItemNotificationEventArgs e)
    {
        if (_output is null || e.NotificationValue is not MonitoredItemNotification notification)
            return;

        var clientHandle = (uint)(item.Handle?.GetHashCode() ?? 0);
        if (!_clientHandleToTagId.TryGetValue(clientHandle, out var tagId))
            return;

        var value = ConvertOpcValue(notification.Value);
        var timestamp = DateTimeOffset.UtcNow;
        var quality = StatusCode.IsGood(notification.Value.StatusCode) ? Quality.Good : Quality.Bad;

        var tagValue = new TagValue(tagId, timestamp, value, quality);

        _ = Task.Run(async () =>
        {
            try
            {
                await _output.WriteAsync(tagValue);
                Interlocked.Increment(ref _successfulReadCount);
                LastSuccessfulRead = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedReadCount);
                _logger.LogWarning(ex, "OpcUa '{Name}' TagId={TagId}: değer kanala yazılamadı.", InstanceName, tagId);
            }
        });
    }

    private void OnSessionKeepAlive(Opc.Ua.Client.ISession session, KeepAliveEventArgs e)
    {
        if (ServiceResult.IsGood(e.Status))
        {
            if (Health != AdapterHealth.Healthy)
            {
                Health = AdapterHealth.Healthy;
                _logger.LogInformation("OpcUa '{Name}' oturum sağlıklı (keep-alive).", InstanceName);
            }
        }
        else
        {
            Health = AdapterHealth.Degraded;
            _logger.LogWarning("OpcUa '{Name}' keep-alive hatası: {Status}", InstanceName, e.Status);
            TriggerReconnectAsync(CancellationToken.None);
        }
    }

    private void OnSessionClosing(object? sender, EventArgs? e)
    {
        Health = AdapterHealth.Degraded;
        _logger.LogWarning("OpcUa '{Name}' oturum kapanıyor, yeniden bağlanma tetikleniyor.", InstanceName);
        TriggerReconnectAsync(CancellationToken.None);
    }

    // -------- Otomatik yeniden bağlanma (exponential backoff) --------

    private void TriggerReconnectAsync(CancellationToken ct)
    {
        CancelReconnect();

        _reconnectCts = new CancellationTokenSource();
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _reconnectCts.Token);
        _reconnectTask = ReconnectWithBackoffAsync(linkedCts.Token);
    }

    private async Task ReconnectWithBackoffAsync(CancellationToken ct)
    {
        var delay = _reconnectInitialDelayMs;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, ct);
                await ReconnectAsync(ct);
                Health = AdapterHealth.Healthy;
                _logger.LogInformation("OpcUa '{Name}' yeniden bağlandı (backoff: {Delay}ms).", InstanceName, delay);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpcUa '{Name}' yeniden bağlanma denemesi başarısız. Sonraki deneme: {Delay}ms.",
                    InstanceName, delay);
                delay = (int)Math.Min(delay * _reconnectBackoffMultiplier, _reconnectMaxDelayMs);
            }
        }
    }

    private void CancelReconnect()
    {
        try
        {
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            _reconnectCts = null;

            if (_reconnectTask is not null)
            {
                try { _reconnectTask.Wait(TimeSpan.FromSeconds(3)); }
                catch { /* yut */ }
                _reconnectTask = null;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OpcUa '{Name}' yeniden bağlanma iptali sırasında hata.", InstanceName);
        }
    }

    // -------- Parametre çözme --------

    private void ParseParameters(JsonObject? parameters)
    {
        if (parameters is null) return;

        if (parameters.TryGetPropertyValue("EndpointUrl", out var epNode) && epNode is not null)
            _endpointUrl = epNode.GetValue<string>() ?? _endpointUrl;
        if (parameters.TryGetPropertyValue("SessionTimeoutMs", out var toNode) && toNode is not null)
            _sessionTimeoutMs = toNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("ReconnectInitialDelayMs", out var ridNode) && ridNode is not null)
            _reconnectInitialDelayMs = ridNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("ReconnectMaxDelayMs", out var rmdNode) && rmdNode is not null)
            _reconnectMaxDelayMs = rmdNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("ReconnectBackoffMultiplier", out var rbmNode) && rbmNode is not null)
            _reconnectBackoffMultiplier = rbmNode.GetValue<double>();
        if (parameters.TryGetPropertyValue("UseSecurity", out var secNode) && secNode is not null)
            _useSecurity = secNode.GetValue<bool>();
        if (parameters.TryGetPropertyValue("Username", out var unNode) && unNode is not null)
            _username = unNode.GetValue<string>();
        if (parameters.TryGetPropertyValue("Password", out var pwNode) && pwNode is not null)
            _password = pwNode.GetValue<string>();
        if (parameters.TryGetPropertyValue("PublishingIntervalMs", out var piNode) && piNode is not null)
            _publishingIntervalMs = piNode.GetValue<int>();
        if (parameters.TryGetPropertyValue("KeepAliveCount", out var kaNode) && kaNode is not null)
            _keepAliveCount = kaNode.GetValue<int>();
    }

    // -------- Yardımcılar --------

    /// <summary>
    /// Sağlam uç nokta seçimi: None → Basic256Sha256 → Basic128Rsa15 → ilk bulunan.
    /// Sunucudan keşfedilen tüm uç noktalar arasından en uygun security policy ile eşleşeni seçer.
    /// </summary>
    private ConfiguredEndpoint? SelectBestEndpoint(ApplicationConfiguration appConfig)
    {
        var endpointConfig = EndpointConfiguration.Create(appConfig);
        var endpointDescription = DiscoverBestEndpointDescription();

        if (endpointDescription is null)
        {
            _logger.LogError("OpcUa '{Name}': Sunucudan uç nokta keşfi başarısız ({Endpoint}).",
                InstanceName, _endpointUrl);
            return null;
        }

        var endpoint = new ConfiguredEndpoint(null, endpointDescription, endpointConfig);

        _logger.LogInformation(
            "OpcUa '{Name}': Seçilen uç nokta — {SecurityPolicy}, {SecurityMode}",
            InstanceName,
            endpointDescription.SecurityPolicyUri ?? "None",
            endpointDescription.SecurityMode);

        return endpoint;
    }

    /// <summary>
    /// Sunucudaki uç noktaları keşfeder ve tercih sırasına göre en uygun olanı seçer:
    /// None → Basic256Sha256 → Basic128Rsa15 → ilk bulunan.
    /// </summary>
    private EndpointDescription? DiscoverBestEndpointDescription()
    {
        var preferredSecurityPolicies = new[]
        {
            SecurityPolicies.None,
            SecurityPolicies.Basic256Sha256,
            SecurityPolicies.Basic128Rsa15,
        };

        EndpointDescriptionCollection? discoveredEndpoints;
        using (var discoveryClient = DiscoveryClient.Create(new Uri(_endpointUrl)))
        {
            discoveredEndpoints = discoveryClient.GetEndpoints(null);
        }

        if (discoveredEndpoints is null || discoveredEndpoints.Count == 0)
            return null;

        _logger.LogDebug(
            "OpcUa '{Name}': {Count} uç nokta keşfedildi — {Endpoints}",
            InstanceName,
            discoveredEndpoints.Count,
            string.Join(", ", discoveredEndpoints.Select(e =>
                $"{e.SecurityPolicyUri?.Split('#').LastOrDefault() ?? "None"}/{e.SecurityMode}")));

        // Sırasıyla tercih edilen security policy'leri dene
        foreach (var policy in preferredSecurityPolicies)
        {
            // Önce SignAndEncrypt dene (sunucu destekliyorsa)
            var bestMatch = discoveredEndpoints
                .Where(e => e.SecurityPolicyUri == policy)
                .OrderByDescending(e => e.SecurityMode)
                .FirstOrDefault();

            if (bestMatch is not null)
                return bestMatch;

            // None policy için sadece None security mode geçerli
            if (policy == SecurityPolicies.None)
            {
                var noneMatch = discoveredEndpoints
                    .FirstOrDefault(e => e.SecurityPolicyUri == SecurityPolicies.None
                        && e.SecurityMode == MessageSecurityMode.None);
                if (noneMatch is not null)
                    return noneMatch;
            }
        }

        // Hiçbiri eşleşmezse bulunan ilk uç noktayı döndür
        return discoveredEndpoints[0];
    }

    private static double ConvertOpcValue(Variant value)
    {
        return value.Value switch
        {
            double d => d,
            float f => f,
            short s => s,
            int i => i,
            long l => l,
            byte b => b,
            bool bo => bo ? 1.0 : 0.0,
            ushort us => us,
            uint ui => ui,
            string s => double.TryParse(s, out var dp) ? dp : 0.0,
            null => 0.0,
            _ => 0.0
        };
    }
}