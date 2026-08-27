using System.Diagnostics;
using System.Text;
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
public sealed class OpcUaAdapter : IProtocolAdapter, IAdapterOutageDiagnostics
{
    private readonly ILogger<OpcUaAdapter> _logger;
    private readonly ITelemetryContext _opcTelemetry = DefaultTelemetry.Create(_ => { });

    // Bağlantı parametreleri (AdapterConfiguration.Parameters içinden çözülür)
    private string _endpointUrl = "opc.tcp://127.0.0.1:4840";
    private int _sessionTimeoutMs = 30000;
    private int _reconnectInitialDelayMs = 500;
    private int _reconnectMaxDelayMs = 30000;
    private double _reconnectBackoffMultiplier = 2.0;
    private bool _useSecurity = false;

    // Development/simulator kolaylığı. UseSecurity=true olduğunda bu bayrak
    // bilinçli olarak yok sayılır; güvenilmeyen sunucu sertifikaları reddedilir.
    private bool _acceptUntrustedCertificates = true;
    private string? _username;
    private string? _password;
    private int _publishingIntervalMs = 500;
    private int _keepAliveCount = 10;

    // Bağlantı durumu
    private Opc.Ua.Client.ISession? _session;
    private Subscription? _subscription;
    private ApplicationInstance? _application;
    private ChannelWriter<TagValue>? _output;
    private CancellationTokenSource? _reconnectCts;
    private Task? _reconnectTask;
    private int _isReconnecting;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    public RetryFailureState OutageDiagnostics { get; } = new();

    // Eşlenmiş etiket listesi
    private IReadOnlyList<TagDefinition> _tags = Array.Empty<TagDefinition>();

    // Interlocked sayaçlar
    private long _successfulReadCount;
    private long _failedReadCount;

    public OpcUaAdapter(AdapterConfiguration configuration, ILogger<OpcUaAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    /// <summary>
    /// OPC UA PKI (Public Key Infrastructure) kök dizini ve alt depoları.
    /// Örnek adından bağımsız, sabit <c>/data/certificates/opcua</c> altında:
    ///   own      — ağ geçidinin kendi istemci sertifikası (otomatik üretilir)
    ///   trusted  — güvenilen sunucu (eş) sertifikaları
    ///   issuers   — güvenilen sertifika otoriteleri / ara sertifikalar
    ///   rejected  — reddedilen sunucu sertifikaları (denetim/inceleme için)
    /// </summary>
    private static class OpcUaPki
    {
        public static string Root => Path.Combine(GatewayPaths.CertificatesDirectory, "opcua");
        public static readonly string[] Stores = { "own", "trusted", "issuers", "rejected" };
    }

    /// <summary>PKI alt dizinlerini önceden oluşturur (SDK deposu açılışta patlamasın).</summary>
    private void EnsurePkiDirectories()
    {
        foreach (var store in OpcUaPki.Stores)
        {
            var dir = Path.Combine(OpcUaPki.Root, store);
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OpcUa '{Name}': PKI dizini oluşturulamadı: {Dir}", InstanceName, dir);
            }
        }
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
        CancelReconnect(waitForCompletion: true);

        await _sessionLock.WaitAsync();
        try
        {
            await RemoveSubscriptionAsync(CancellationToken.None);

            if (_session is not null)
            {
                _session.KeepAlive -= OnSessionKeepAlive;
                _session.SessionClosing -= OnSessionClosing;
                await _session.CloseAsync(CancellationToken.None).ConfigureAwait(false);
                _session.Dispose();
                _session = null;
            }

            if (_application is not null)
            {
                await _application.StopAsync().ConfigureAwait(false);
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

    /// <summary>
    /// Oturumu kapatıp yeniden kurar. Başarısız olursa istisna fırlatır; arka plan
    /// yeniden bağlanma döngüsü (<see cref="ReconnectLoopAsync"/>) bunu yakalayıp
    /// üstel geri çekilme ile tekrar dener.
    /// </summary>
    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        // Güncel parametreleri (EndpointUrl/UseSecurity vb.) yeniden oku — "Kaydet & Uygula"
        // adaptörü yeniden yaratmadan yeni uç noktayı çalışan örneğe uygular.
        ParseParameters(Configuration.Parameters);

        _logger.LogInformation("OpcUa '{Name}' yeniden bağlanma başlatılıyor... ({Endpoint})", InstanceName, _endpointUrl);

        await TearDownSessionAsync(cancellationToken).ConfigureAwait(false);
        await ConnectAndSubscribeAsync(cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("OpcUa '{Name}' yeniden bağlanma başarılı.", InstanceName);
    }

    /// <summary>Mevcut abonelik ve oturumu güvenle kapatır (hata yutulur).</summary>
    private async Task TearDownSessionAsync(CancellationToken ct)
    {
        await _sessionLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await RemoveSubscriptionAsync(ct).ConfigureAwait(false);

            if (_session is not null)
            {
                try
                {
                    _session.KeepAlive -= OnSessionKeepAlive;
                    _session.SessionClosing -= OnSessionClosing;
                    await _session.CloseAsync(ct).ConfigureAwait(false);
                    _session.Dispose();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "OpcUa '{Name}' oturum kapatma hatası (yok sayıldı).", InstanceName);
                }
                finally
                {
                    _session = null;
                }
            }
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    public async Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        _tags = tags;

        // Oturum canlıysa tam yeniden bağlanmaya gerek yok — yalnızca aboneliği
        // yeniden kur. Bu, keşif sonrası içe aktarımın anında etkili olmasını sağlar.
        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            if (_session is { Connected: true })
            {
                await CreateSubscriptionAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation(
                    "OpcUa '{Name}' etiket eşlemeleri güncellendi ({Count} etiket), abonelik yenilendi.",
                    InstanceName, _tags.Count);
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "OpcUa '{Name}' abonelik yenileme başarısız; yeniden bağlanma tetiklenecek.", InstanceName);
        }
        finally
        {
            _sessionLock.Release();
        }

        // Adaptör henüz başlatılmadıysa (StartAsync çağrılmadı) yeniden bağlanma
        // tetiklemeye gerek yok — StartAsync zaten bağlanıp aboneliği kuracak.
        if (_output is null)
        {
            _logger.LogInformation(
                "OpcUa '{Name}' etiket eşlemeleri güncellendi ({Count} etiket); adaptör henüz başlatılmadı.",
                InstanceName, _tags.Count);
            return;
        }

        // Oturum yoksa/koptuysa yeniden bağlanma döngüsü aboneliği kuracaktır.
        _logger.LogInformation(
            "OpcUa '{Name}' etiket eşlemeleri güncellendi ({Count} etiket); oturum kapalı, yeniden bağlanılıyor.",
            InstanceName, _tags.Count);
        TriggerReconnect();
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
            // OPC UA PKI kökü — tüm örnekler için sabit /data/certificates/opcua
            // altında toplanır (own / trusted / rejected). Dizinler önceden
            // oluşturulur; SDK deposu açılışta eksik dizinde patlamasın.
            EnsurePkiDirectories();

            var autoAcceptUntrusted = OpcUaSecurityPolicy.ShouldAutoAcceptUntrusted(
                _useSecurity,
                _acceptUntrustedCertificates);

            if (_useSecurity && _acceptUntrustedCertificates)
            {
                _logger.LogWarning(
                    "OpcUa '{Name}': UseSecurity=true olduğu için AcceptUntrustedCertificates=true yok sayıldı. " +
                    "Sunucu sertifikası trusted store içinde bulunmalıdır.",
                    InstanceName);
            }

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
                        StorePath = Path.Combine(OpcUaPki.Root, "own"),
                        SubjectName = $"CN=EdgeGateway-{InstanceName},O=EdgeGateway,C=DE"
                    },
                    // Güvenilir eş (sunucu) sertifikaları — /data/certificates/opcua/trusted
                    TrustedPeerCertificates = new CertificateTrustList
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(OpcUaPki.Root, "trusted")
                    },
                    TrustedIssuerCertificates = new CertificateTrustList
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(OpcUaPki.Root, "issuers")
                    },
                    // Reddedilen sunucu sertifikaları denetim için saklanır —
                    // /data/certificates/opcua/rejected. Operatör bir sertifikayı
                    // buradan güvenilir depoya taşıyarak MITM koruması altında onaylar.
                    RejectedCertificateStore = new CertificateStoreIdentifier
                    {
                        StoreType = CertificateStoreType.Directory,
                        StorePath = Path.Combine(OpcUaPki.Root, "rejected")
                    },
                    AutoAcceptUntrustedCertificates = autoAcceptUntrusted,
                    RejectSHA1SignedCertificates = false,
                    AddAppCertToTrustedStore = true
                },
                TransportConfigurations = new TransportConfigurationCollection(),
                TransportQuotas = new TransportQuotas { OperationTimeout = _sessionTimeoutMs },
                ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = _sessionTimeoutMs }
            };

            await appConfig.ValidateAsync(ApplicationType.Client, ct).ConfigureAwait(false);

            // Güvenli bağlantıda trust-store zorunludur. Development modunda ve
            // yalnızca UseSecurity=false iken explicit AcceptUntrustedCertificates
            // seçimi self-signed simülatörler için kullanılabilir.
            appConfig.SecurityConfiguration.AutoAcceptUntrustedCertificates = autoAcceptUntrusted;

            appConfig.CertificateValidator.CertificateValidation += (validator, e) =>
            {
                var subject = e.Certificate?.Subject ?? "(bilinmiyor)";
                var thumbprint = e.Certificate?.Thumbprint ?? "(bilinmiyor)";

                if (autoAcceptUntrusted)
                {
                    _logger.LogWarning(
                        "OpcUa '{Name}': GÜVENİLMEYEN sunucu sertifikası development/insecure modda " +
                        "OTOMATİK KABUL edildi — {Endpoint} | subject: {Subject} | thumbprint: {Thumbprint} | hata: {Error}",
                        InstanceName, _endpointUrl, subject, thumbprint, e.Error?.StatusCode);
                    e.Accept = true;
                    return;
                }

                // Reddedilen sertifika denetim için 'rejected' deposuna SDK tarafından
                // yazılır; operatör inceleyip güvenilir depoya taşıyarak onaylayabilir.
                _logger.LogError(
                    "OpcUa '{Name}': Sunucu sertifikası REDDEDİLDİ ({Error}) — subject: {Subject} | " +
                    "thumbprint: {Thumbprint}. Denetim için /data/certificates/opcua/rejected altına yazıldı. " +
                    "Güvenmek için sertifikayı /data/certificates/opcua/trusted altına taşıyın.",
                    InstanceName, e.Error?.StatusCode, subject, thumbprint);
                e.Accept = false;
            };

            var application = new ApplicationInstance(appConfig, _opcTelemetry);

            // İstemci sertifikasını otomatik oluştur (2048-bit RSA, güvenli endpoint için zorunlu).
            bool hasAppCertificate;
            try
            {
                hasAppCertificate = await application.CheckApplicationInstanceCertificatesAsync(false, 2048, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception certEx)
            {
                if (_useSecurity)
                {
                    throw new InvalidOperationException(
                        $"OPC UA '{InstanceName}': Secure mode istemci sertifikası hazırlanamadığı için bağlantı reddedildi.",
                        certEx);
                }

                _logger.LogWarning(certEx,
                    "OpcUa '{Name}': İstemci sertifikası hazırlanamadı; UseSecurity=false olduğu için " +
                    "yalnızca insecure endpoint ile bağlantı denenebilir.",
                    InstanceName);
                hasAppCertificate = false;
            }

            if (_useSecurity && !hasAppCertificate)
            {
                throw new InvalidOperationException(
                    $"OPC UA '{InstanceName}': Secure mode geçerli bir 2048-bit istemci sertifikası gerektirir.");
            }

            if (hasAppCertificate)
            {
                _logger.LogInformation(
                    "OpcUa '{Name}': İstemci sertifikası hazır (2048-bit).",
                    InstanceName);
            }
            else
            {
                _logger.LogWarning(
                    "OpcUa '{Name}': İstemci sertifikası yok; yalnızca SecurityPolicy=None bağlantısı güvenle kullanılabilir.",
                    InstanceName);
            }

            _application = application;

            var configuredEndpoint = await SelectBestEndpointAsync(appConfig, ct).ConfigureAwait(false);
            if (configuredEndpoint is null)
            {
                var securityRequirement = _useSecurity ? "secure" : "compatible";
                throw new InvalidOperationException(
                    $"OPC UA '{InstanceName}': {securityRequirement} uç nokta bulunamadı ({_endpointUrl})");
            }

            UserIdentity userIdentity = _username is not null
                ? new UserIdentity(_username, Encoding.UTF8.GetBytes(_password ?? string.Empty))
                : new UserIdentity(new AnonymousIdentityToken());

            _session = await new DefaultSessionFactory(_opcTelemetry).CreateAsync(
                appConfig,
                configuredEndpoint,
                false,
                false,
                appConfig.ApplicationName,
                (uint)_sessionTimeoutMs,
                userIdentity,
                null,
                ct).ConfigureAwait(false);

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

        await RemoveSubscriptionAsync(ct).ConfigureAwait(false);

        _subscription = new Subscription(_session.DefaultSubscription)
        {
            PublishingInterval = _publishingIntervalMs,
            KeepAliveCount = (uint)_keepAliveCount,
            LifetimeCount = (uint)(_keepAliveCount * 2),
            PublishingEnabled = true,
        };

        var monitoredItems = new List<MonitoredItem>();

        foreach (var tag in _tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Address))
            {
                _logger.LogWarning(
                    "OpcUa '{Name}': TagId={TagId} adres (NodeId) içermiyor, atlanıyor.",
                    InstanceName, tag.TagId);
                continue;
            }

            NodeId nodeId;
            try
            {
                // NodeId.Parse: "ns=3;s=FastUInt1" biçimini doğru çözer.
                // new NodeId(string) metni namespace 0'da String identifier sanar
                // ve sunucu "BadNodeIdUnknown" döndürür (abonelik sessizce boş kalır).
                nodeId = NodeId.Parse(tag.Address);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "OpcUa '{Name}': TagId={TagId} için geçersiz NodeId '{Address}', atlanıyor.",
                    InstanceName, tag.TagId, tag.Address);
                continue;
            }

            var item = new MonitoredItem(_opcTelemetry, new MonitoredItemOptions
            {
                DisplayName = string.IsNullOrWhiteSpace(tag.Name) ? tag.TagId : tag.Name,
                StartNodeId = nodeId,
                AttributeId = Attributes.Value,
                SamplingInterval = tag.ScanRateMs > 0 ? tag.ScanRateMs : _publishingIntervalMs,
                QueueSize = 1,
                DiscardOldest = true
                // Bildirim geri çağrısında etiketi bulmak için TagId'yi doğrudan
                // öğeye iliştir. (Önceki sürüm Handle'ı hiç atamıyordu; bu yüzden
                // tüm bildirimler eşleşmeyip sessizce düşüyordu.)
            });
            item.Handle = tag.TagId;

            item.Notification += OnMonitoredItemNotification;
            monitoredItems.Add(item);
        }

        if (monitoredItems.Count == 0)
        {
            _logger.LogWarning(
                "OpcUa '{Name}': abone olunacak etiket yok. Etiket keşfi/içe aktarımı yapıldı mı?",
                InstanceName);
            return;
        }

        _subscription.AddItems(monitoredItems);
        _session.AddSubscription(_subscription);
        await _subscription.CreateAsync(ct).ConfigureAwait(false);

        // Sunucunun her öğeyi gerçekten kabul ettiğini doğrula.
        var rejected = _subscription.MonitoredItems
            .Where(i => ServiceResult.IsBad(i.Status.Error))
            .ToList();

        foreach (var bad in rejected)
        {
            _logger.LogWarning(
                "OpcUa '{Name}': '{Node}' izlenemiyor — {Error}",
                InstanceName, bad.StartNodeId, bad.Status.Error);
        }

        _logger.LogInformation(
            "OpcUa '{Name}' abonelik oluşturuldu: {Accepted}/{Total} öğe aktif, yayın aralığı {Interval}ms.",
            InstanceName, monitoredItems.Count - rejected.Count, monitoredItems.Count, _publishingIntervalMs);
    }

    private async Task RemoveSubscriptionAsync(CancellationToken ct)
    {
        if (_subscription is not null && _session is not null)
        {
            try
            {
                await _subscription.DeleteAsync(true, ct).ConfigureAwait(false);
                await _session.RemoveSubscriptionAsync(_subscription, ct).ConfigureAwait(false);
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

    }

    // -------- Yazma (kontrol komutu) --------

    /// <summary>
    /// OPC UA düğümüne değer yazar (supervisory control).
    ///
    /// GÜVENLİK NOTU: Bu metot erişim denetimi YAPMAZ — yazılabilirlik kontrolü
    /// ve denetim kaydı çağıran katmanın (TagWriteService) sorumluluğundadır.
    /// Burada yalnızca protokol düzeyinde yazma gerçekleştirilir.
    /// </summary>
    /// <param name="nodeId">Hedef düğüm ("ns=3;s=FastUInt1").</param>
    /// <param name="value">Yazılacak sayısal değer.</param>
    /// <param name="ct">İptal belirteci.</param>
    /// <returns>Sunucunun döndürdüğü durum kodu ile sonuç.</returns>
    public async Task<OpcWriteResult> WriteNodeAsync(
        string nodeId,
        double value,
        CancellationToken ct = default)
    {
        var session = _session;

        if (session is null || !session.Connected)
        {
            return OpcWriteResult.Fail("OPC UA oturumu bağlı değil.");
        }

        NodeId parsedNode;
        try
        {
            parsedNode = NodeId.Parse(nodeId);
        }
        catch (Exception ex)
        {
            return OpcWriteResult.Fail($"Geçersiz NodeId '{nodeId}': {ex.Message}");
        }

        try
        {
            // Sunucunun beklediği veri tipini öğren: yanlış tiple yazmak
            // BadTypeMismatch üretir. DataType attribute'u yerine mevcut
            // değerin CLR tipini kullanmak pratikte en güvenilir yöntemdir.
            var current = await session.ReadValueAsync(parsedNode, ct).ConfigureAwait(false);
            var converted = ConvertToServerType(value, current?.Value);

            var writeValue = new WriteValue
            {
                NodeId = parsedNode,
                AttributeId = Attributes.Value,
                Value = new DataValue(new Variant(converted)),
            };

            var response = await session.WriteAsync(
                requestHeader: null,
                nodesToWrite: new WriteValueCollection { writeValue },
                ct).ConfigureAwait(false);

            var status = response?.Results is { Count: > 0 }
                ? response.Results[0]
                : Opc.Ua.StatusCodes.BadUnknownResponse;

            if (StatusCode.IsBad(status))
            {
                _logger.LogWarning(
                    "OpcUa '{Name}': {Node} düğümüne yazma reddedildi — {Status}",
                    InstanceName, nodeId, status);
                return OpcWriteResult.Fail($"Sunucu yazmayı reddetti: {status}");
            }

            _logger.LogInformation(
                "OpcUa '{Name}': {Node} = {Value} yazıldı ({Status}).",
                InstanceName, nodeId, value, status);

            return new OpcWriteResult
            {
                Success = true,
                StatusCode = status.ToString(),
                OldValue = ConvertOpcValue(current?.WrappedValue ?? default),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpcUa '{Name}': {Node} yazma hatası.", InstanceName, nodeId);
            return OpcWriteResult.Fail(ex.Message);
        }
    }

    /// <summary>
    /// Yazılacak değeri sunucudaki mevcut değerin CLR tipine dönüştürür.
    /// OPC UA katı tiplidir; double yazmak uint16 bir düğümde hata verir.
    /// </summary>
    private static object ConvertToServerType(double value, object? currentValue) => currentValue switch
    {
        float => (float)value,
        double => value,
        short => (short)Math.Round(value),
        ushort => (ushort)Math.Round(Math.Max(0, value)),
        int => (int)Math.Round(value),
        uint => (uint)Math.Round(Math.Max(0, value)),
        long => (long)Math.Round(value),
        ulong => (ulong)Math.Round(Math.Max(0, value)),
        byte => (byte)Math.Round(Math.Clamp(value, 0, 255)),
        sbyte => (sbyte)Math.Round(Math.Clamp(value, -128, 127)),
        bool => Math.Abs(value) > double.Epsilon,
        string => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        // Tip bilinmiyorsa double olarak dene.
        _ => value,
    };

    // -------- Callback'ler --------

    private void OnMonitoredItemNotification(MonitoredItem item, MonitoredItemNotificationEventArgs e)
    {
        var output = _output;
        if (output is null) return;

        // Etiket kimliği doğrudan öğeye iliştirilmiştir (CreateSubscriptionAsync).
        if (item.Handle is not string tagId || string.IsNullOrEmpty(tagId))
        {
            _logger.LogDebug(
                "OpcUa '{Name}': '{Node}' bildirimi eşlenemedi (Handle boş).",
                InstanceName, item.StartNodeId);
            return;
        }

        if (e.NotificationValue is not MonitoredItemNotification notification)
            return;

        var dataValue = notification.Value;
        if (dataValue is null) return;

        var isGood = StatusCode.IsGood(dataValue.StatusCode);
        if (!isGood)
        {
            Interlocked.Increment(ref _failedReadCount);
        }

        // Sunucu zaman damgasını tercih et; yoksa yerel saate düş.
        var timestamp = dataValue.SourceTimestamp != DateTime.MinValue
            ? new DateTimeOffset(dataValue.SourceTimestamp.ToUniversalTime(), TimeSpan.Zero)
            : DateTimeOffset.UtcNow;

        var tagValue = new TagValue(
            tagId,
            timestamp,
            ConvertOpcValue(dataValue.WrappedValue),
            isGood ? Quality.Good : Quality.Bad);

        // Kanal doluysa OPC UA yayın iş parçacığını bloklamadan yaz.
        if (output.TryWrite(tagValue))
        {
            if (isGood)
            {
                Interlocked.Increment(ref _successfulReadCount);
                LastSuccessfulRead = DateTime.UtcNow;
            }
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await output.WriteAsync(tagValue).ConfigureAwait(false);
                if (isGood)
                {
                    Interlocked.Increment(ref _successfulReadCount);
                    LastSuccessfulRead = DateTime.UtcNow;
                }
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedReadCount);
                _logger.LogWarning(ex,
                    "OpcUa '{Name}' TagId={TagId}: değer kanala yazılamadı.", InstanceName, tagId);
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
            TriggerReconnect();
        }
    }

    private void OnSessionClosing(object? sender, EventArgs? e)
    {
        Health = AdapterHealth.Degraded;
        _logger.LogWarning("OpcUa '{Name}' oturum kapanıyor, yeniden bağlanma tetikleniyor.", InstanceName);
        TriggerReconnect();
    }

    // -------- Otomatik yeniden bağlanma (exponential backoff) --------

    /// <summary>
    /// Arka planda üstel geri çekilmeli yeniden bağlanma döngüsünü başlatır.
    /// Tek-uçuş (single-flight): döngü zaten çalışıyorsa yeni bir tane başlatılmaz.
    /// Çağıran iş parçacığını (OPC UA keep-alive callback'i) ASLA bloklamaz.
    /// </summary>
    private void TriggerReconnect()
    {
        if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0)
        {
            _logger.LogDebug("OpcUa '{Name}' yeniden bağlanma zaten devam ediyor.", InstanceName);
            return;
        }

        var cts = new CancellationTokenSource();
        _reconnectCts = cts;
        _reconnectTask = Task.Run(() => ReconnectLoopAsync(cts.Token));
    }

    /// <summary>
    /// Bağlantı kurulana veya iptal edilene kadar üstel geri çekilme ile dener:
    /// 500ms → 1s → 2s → … → 30s (üst sınır).
    /// </summary>
    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        var delay = _reconnectInitialDelayMs;
        var attempt = 0;
        var failureState = OutageDiagnostics;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                attempt++;
                try
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                    await ReconnectAsync(ct).ConfigureAwait(false);

                    Health = AdapterHealth.Healthy;
                    _logger.LogInformation(
                        "OpcUa '{Name}' yeniden bağlandı ({Attempt}. deneme, gecikme {Delay}ms).",
                        InstanceName, attempt, delay);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Health = AdapterHealth.Degraded;
                    if (failureState.EnterFailure(ex.Message))
                        _logger.LogWarning("OpcUa '{Name}' bağlantısı kesildi; arka planda yeniden denenecek. Outage={OutageCount}, attempt={Attempt}, lastFailure={LastFailure}, error={Error}",
                            InstanceName, failureState.OutageCount, failureState.AttemptCount, failureState.LastFailureAt, failureState.LastError);
                    else
                        _logger.LogDebug("OpcUa '{Name}' hâlâ çevrimdışı (deneme {Attempt}, sonraki {Delay}ms).", InstanceName, attempt, delay);
                    delay = (int)Math.Min(delay * _reconnectBackoffMultiplier, _reconnectMaxDelayMs);
                }
            }
        }
        finally
        {
            // Döngü bittiğinde bayrağı serbest bırak ki sonraki kopmada yeniden tetiklenebilsin.
            Interlocked.Exchange(ref _isReconnecting, 0);
        }
    }

    /// <summary>
    /// Devam eden yeniden bağlanma döngüsünü iptal eder. Bloklamaz — yalnızca
    /// <see cref="StopAsync"/> kısa bir süre bekler.
    /// </summary>
    private void CancelReconnect(bool waitForCompletion = false)
    {
        var cts = Interlocked.Exchange(ref _reconnectCts, null);
        var task = Interlocked.Exchange(ref _reconnectTask, null);

        try
        {
            cts?.Cancel();

            if (waitForCompletion && task is not null)
            {
                try { task.Wait(TimeSpan.FromSeconds(3)); }
                catch { /* iptal istisnaları beklenir */ }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OpcUa '{Name}' yeniden bağlanma iptali sırasında hata.", InstanceName);
        }
        finally
        {
            cts?.Dispose();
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
        if (parameters.TryGetPropertyValue("AcceptUntrustedCertificates", out var autNode) && autNode is not null)
            _acceptUntrustedCertificates = autNode.GetValue<bool>();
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
    /// Sunucudan keşfedilen uç noktalar arasından konfigürasyona uygun olanı seçer.
    /// UseSecurity=true olduğunda SecurityPolicy=None hiçbir koşulda fallback değildir.
    /// </summary>
    private async Task<ConfiguredEndpoint?> SelectBestEndpointAsync(
        ApplicationConfiguration appConfig,
        CancellationToken cancellationToken)
    {
        var endpointConfig = EndpointConfiguration.Create(appConfig);
        var endpointDescription = await DiscoverBestEndpointDescriptionAsync(cancellationToken).ConfigureAwait(false);

        if (endpointDescription is null)
        {
            _logger.LogError(
                "OpcUa '{Name}': Sunucudan {Mode} uç nokta seçilemedi ({Endpoint}).",
                InstanceName,
                _useSecurity ? "güvenli" : "uyumlu",
                _endpointUrl);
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
    /// Sunucudaki uç noktaları keşfeder. Güvenli mod fail-closed çalışır: yalnızca
    /// Sign/SignAndEncrypt + SecurityPolicy!=None uç noktaları seçilebilir.
    /// </summary>
    private async Task<EndpointDescription?> DiscoverBestEndpointDescriptionAsync(
        CancellationToken cancellationToken)
    {
        using var discoveryClient = await DiscoveryClient.CreateAsync(
            new Uri(_endpointUrl),
            _opcTelemetry,
            DiagnosticsMasks.None,
            cancellationToken).ConfigureAwait(false);
        var discoveredEndpoints = await discoveryClient
            .GetEndpointsAsync(null, cancellationToken)
            .ConfigureAwait(false);

        if (discoveredEndpoints is null || discoveredEndpoints.Count == 0)
            return null;

        _logger.LogDebug(
            "OpcUa '{Name}': {Count} uç nokta keşfedildi — {Endpoints}",
            InstanceName,
            discoveredEndpoints.Count,
            string.Join(", ", discoveredEndpoints.Select(e =>
                $"{e.SecurityPolicyUri?.Split('#').LastOrDefault() ?? "None"}/{e.SecurityMode}")));

        var selected = OpcUaSecurityPolicy.SelectBest(discoveredEndpoints, _useSecurity);
        if (selected is null && _useSecurity)
        {
            _logger.LogError(
                "OpcUa '{Name}': UseSecurity=true fakat sunucu güvenli OPC UA endpoint sunmuyor. " +
                "SecurityPolicy=None'a downgrade yapılmadı.",
                InstanceName);
        }

        return selected;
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
/// <summary>OPC UA yazma işleminin sonucu.</summary>
public sealed class OpcWriteResult
{
    public bool Success { get; set; }
    public string StatusCode { get; set; } = string.Empty;
    public string? Error { get; set; }

    /// <summary>Yazmadan hemen önce okunan değer (denetim izi için).</summary>
    public double? OldValue { get; set; }

    public static OpcWriteResult Fail(string error) => new() { Success = false, Error = error };
}
