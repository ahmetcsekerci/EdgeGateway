using System.Globalization;
using System.Runtime.CompilerServices;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using FluentModbus;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Modbus/OPC UA/MQTT protokolleri uzerinde etiket kesfi yapan tarayici.
/// Kayitli adaptorleri tarayarak register/node adreslerini TagDefinition'a cevirir.
/// </summary>
public sealed class DiscoveryScanner : IDiscoveryScanner
{
    private readonly ProtocolAdapterRegistry _registry;
    private readonly IAdapterInstanceRepository _instances;
    private readonly bool _allowDevelopmentTrust;
    private readonly ILogger<DiscoveryScanner> _logger;
    private readonly ITelemetryContext _opcTelemetry = DefaultTelemetry.Create(_ => { });
    /// <summary>MQTT keşfinde canlı konuların dinleneceği süre (saniye).</summary>
    private const int MqttListenSeconds = 5;

    private DiscoveryProgress _progress = new();

    public DiscoveryScanner(ProtocolAdapterRegistry registry, IAdapterInstanceRepository instances, IHostEnvironment environment, ILogger<DiscoveryScanner> logger)
    {
        _registry = registry;
        _instances = instances;
        _allowDevelopmentTrust = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        _logger = logger;
    }

    public DiscoveryProgress CurrentProgress => _progress;

    public async Task<IReadOnlyList<TagDefinition>> DiscoverAsync(
        string adapterInstanceId,
        CancellationToken ct = default)
    {
        _progress = new DiscoveryProgress
        {
            IsScanning = true,
            StartedAt = DateTime.UtcNow
        };

        var discovered = new List<TagDefinition>();

        try
        {
            // "OPC-UA", "opcua", "OpcUa", "opc.ua" → hepsi "opcua" kanonik anahtarına iner.
            var instance = await _instances.GetByIdAsync(adapterInstanceId, ct)
                ?? throw new KeyNotFoundException($"Connection '{adapterInstanceId}' does not exist.");
            var normalized = AdapterTypeKey.Normalize(instance.Protocol);
            var connectionString = ConnectionString(instance, normalized);

            _logger.LogInformation(
                "Etiket keşfi başlıyor: adapterType={AdapterType} (kanonik={Normalized}), connectionString={ConnectionString}",
                instance.Id, normalized, "(configured connection)");

            // The persisted Connection is authoritative for endpoint, protocol,
            // unit/filter settings, and every generated tag binding.
            switch (normalized)
            {
                case AdapterTypeKey.Modbus:
                    discovered.AddRange(await ScanModbusAsync(connectionString, instance.Id, (byte)instance.SlaveId, ct));
                    break;

                case AdapterTypeKey.Mqtt:
                    discovered.AddRange(await ScanMqttTopicsAsync(connectionString, instance.Id, ct));
                    break;

                case AdapterTypeKey.OpcUa:
                    {
                        var opcTags = await ScanOpcUaNodesAsync(connectionString, instance.Id, ct);
                        discovered.AddRange(opcTags);
                    }
                    break;

                default:
                    {
                        // Bilinmeyen protokol: kayıtlı bir adaptör varsa onun
                        // yapılandırılmış etiketlerini döndür, yoksa açıklayıcı hata ver.
                        var registered = _registry.Get(instance.Id);
                        var configTags = registered?.Configuration.Tags;
                        if (configTags is { Count: > 0 })
                        {
                            discovered.AddRange(configTags);
                            _progress.TotalScanned = configTags.Count;
                        }
                        else
                        {
                            var known = _registry.GetAll()
                                .Select(r => r.Configuration.AdapterType)
                                .Distinct()
                                .ToList();
                            _progress.Errors++;
                            _progress.ErrorMessage =
                                $"Desteklenmeyen protokol '{instance.Protocol}'. Desteklenenler: opcua, modbus, mqtt." +
                                (known.Count > 0 ? $" Kayıtlı adaptörler: {string.Join(", ", known)}." : string.Empty);
                        }
                    }
                    break;
            }

            _progress.TagsDiscovered = discovered.Count;

            _logger.LogInformation(
                "Etiket keşfi tamamlandı: {Count} etiket, {Errors} hata.",
                discovered.Count, _progress.Errors);
        }
        catch (Exception ex)
        {
            _progress.Errors++;
            _progress.ErrorMessage = ex.Message;
        }
        finally
        {
            _progress.CompletedAt = DateTime.UtcNow;
            _progress.IsScanning = false;
        }

        return discovered;
    }

    // --- Modbus tarayici ---

    /// <summary>
    /// Modbus keşfi: cihaza GERÇEKTEN bağlanır ve istenen holding register
    /// aralığını okur; yalnızca cihazın yanıt verdiği adresler döndürülür.
    ///
    /// Modbus'ta gözatma (browse) yoktur, bu yüzden aralık taranır — ancak
    /// okunamayan adresler artık etiket olarak üretilmez. (Önceki sürüm hiç
    /// bağlanmadan 100 uydurma register döndürüyordu.)
    /// connectionString biçimi: "host:port" veya "host:port/başlangıç-bitiş".
    /// </summary>
    private async Task<List<TagDefinition>> ScanModbusAsync(
        string connectionString,
        string adapterInstanceId,
        byte unitIdentifier,
        CancellationToken ct)
    {
        var (host, port, startRegister, endRegister) = ParseModbusConnection(connectionString);
        var discovered = new List<TagDefinition>();

        _logger.LogInformation(
            "Modbus kesif: {Host}:{Port} uzerinde {Start}-{End} holding register araligi taranıyor.",
            host, port, startRegister, endRegister);

        ModbusTcpClient? client = null;
        try
        {
            client = new ModbusTcpClient { ConnectTimeout = 5000, ReadTimeout = 5000 };
            // Konteyner/DNS adlarını (örn. "modbus-sim") IPEndPoint'e çöz — string
            // aşırı yüklemesi yalnızca sayısal IP kabul eder.
            var endpoint = ModbusEndpoint.Resolve(host, port);
            await Task.Run(() => client.Connect(endpoint), ct).ConfigureAwait(false);

            for (var reg = startRegister; reg <= endRegister; reg++)
            {
                ct.ThrowIfCancellationRequested();

                _progress.CurrentAddress = $"HR{reg}";
                _progress.TotalScanned++;

                try
                {
                    // Modbus adresleme: 4xxxx gösterimi 0-tabanlı ofsete çevrilir.
                    var offset = reg >= 40001 ? reg - 40001 : reg;

                    // ReadHoldingRegisters Span<T> döndürür; Span async metotta
                    // tutulamayacağı için dizi kopyası senkron lambda içinde alınır.
                    var data = await Task.Run(
                        () => client.ReadHoldingRegisters<ushort>(unitIdentifier, (ushort)offset, 1).ToArray(),
                        ct).ConfigureAwait(false);

                    if (data.Length == 0)
                    {
                        continue;
                    }

                    // Opsiyonel register haritası (docs/modbus_register_map.json) varsa,
                    // register numarası insan-okunur Tag ID + açıklama + ölçekleme ile eşlenir.
                    var alias = RegisterMap.GetValueOrDefault(reg);

                    discovered.Add(new TagDefinition
                    {
                        TagId = alias?.TagId ?? $"HR{reg}",
                        Name = alias?.Name ?? $"Holding Register {reg}",
                        Description = alias?.Description
                            ?? "Modbus TCP holding register (okuma ile doğrulandı)",
                        Address = $"{reg}",
                        Unit = alias?.Unit ?? "",
                        Enabled = true,
                        DataType = alias?.DataType ?? "uint16",
                        Protocol = AdapterTypeKey.Modbus,
                        AdapterInstance = adapterInstanceId,
                        RawMin = alias?.RawMin,
                        RawMax = alias?.RawMax,
                        ScaledMin = alias?.ScaledMin,
                        ScaledMax = alias?.ScaledMax,
                    });

                    _progress.TagsDiscovered = discovered.Count;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Cihaz bu adresi desteklemiyor (IllegalDataAddress) — atla.
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _progress.Errors++;
            _progress.ErrorMessage = $"Modbus cihazına bağlanılamadı ({host}:{port}): {ex.Message}";
            _logger.LogError(ex, "Modbus kesif hatasi: {Host}:{Port}", host, port);
        }
        finally
        {
            try { client?.Disconnect(); } catch { /* yok say */ }
            client?.Dispose();
        }

        if (discovered.Count == 0 && _progress.ErrorMessage is null)
        {
            _progress.ErrorMessage =
                $"{host}:{port} cihazı {startRegister}-{endRegister} aralığındaki hiçbir register'a yanıt vermedi.";
        }

        return discovered;
    }

    /// <summary>
    /// Register → insan-okunur takma ad eşlemesi (docs/modbus_register_map.json).
    /// Bir kez tembel yüklenir; dosya yoksa boş sözlük döner (davranış değişmez).
    /// </summary>
    private sealed record ModbusRegisterAlias(
        string TagId, string Name, string Description, string Unit, string DataType,
        double? RawMin, double? RawMax, double? ScaledMin, double? ScaledMax);

    private static readonly Lazy<Dictionary<int, ModbusRegisterAlias>> _registerMap =
        new(LoadRegisterMap);

    private static Dictionary<int, ModbusRegisterAlias> RegisterMap => _registerMap.Value;

    private static Dictionary<int, ModbusRegisterAlias> LoadRegisterMap()
    {
        var map = new Dictionary<int, ModbusRegisterAlias>();
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "modbus_register_map.json");
            if (!File.Exists(path))
            {
                return map;
            }

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (!int.TryParse(entry.Name, out var reg)) continue;
                var e = entry.Value;

                static string Str(System.Text.Json.JsonElement el, string prop, string fallback) =>
                    el.TryGetProperty(prop, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                        ? (v.GetString() ?? fallback) : fallback;
                static double? Num(System.Text.Json.JsonElement el, string prop) =>
                    el.TryGetProperty(prop, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number
                        ? v.GetDouble() : null;

                map[reg] = new ModbusRegisterAlias(
                    Str(e, "tagId", $"HR{reg}"),
                    Str(e, "name", $"Holding Register {reg}"),
                    Str(e, "description", "Modbus TCP holding register"),
                    Str(e, "unit", ""),
                    Str(e, "dataType", "uint16"),
                    Num(e, "rawMin"), Num(e, "rawMax"), Num(e, "scaledMin"), Num(e, "scaledMax"));
            }
        }
        catch
        {
            // Bozuk/eksik harita keşfi engellemez — jenerik adlandırmaya düşülür.
        }

        return map;
    }

    /// <summary>"host:port" veya "host:port/başlangıç-bitiş" biçimini çözümler.</summary>
    private static (string Host, int Port, int Start, int End) ParseModbusConnection(string connectionString)
    {
        var host = "127.0.0.1";
        var port = 502;
        var start = 40001;
        var end = 40100;

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var value = connectionString.Trim();

            var slash = value.IndexOf('/');
            if (slash >= 0)
            {
                var range = value[(slash + 1)..].Split('-');
                if (range.Length == 2
                    && int.TryParse(range[0], out var parsedStart)
                    && int.TryParse(range[1], out var parsedEnd)
                    && parsedEnd >= parsedStart)
                {
                    start = parsedStart;
                    // Tarama süresini sınırla: en fazla 500 register.
                    end = Math.Min(parsedEnd, parsedStart + 500);
                }
                value = value[..slash];
            }

            var colon = value.LastIndexOf(':');
            if (colon > 0)
            {
                if (int.TryParse(value[(colon + 1)..], out var parsedPort) && parsedPort is > 0 and <= 65535)
                {
                    port = parsedPort;
                }
                host = value[..colon];
            }
            else if (value.Length > 0)
            {
                host = value;
            }
        }

        return (host, port, start, end);
    }

    // --- MQTT tarayici ---

    /// <summary>
    /// MQTT keşfi: broker'a bağlanır, joker konuya (varsayılan "#") abone olur ve
    /// kısa bir dinleme penceresi boyunca GERÇEKTEN yayınlanan konuları toplar.
    ///
    /// MQTT'de konu listesini sorgulayan bir protokol çağrısı yoktur; tek doğru
    /// yöntem bir süre dinlemektir. (Önceki sürüm sabit kodlanmış örnek konuları
    /// keşfedilmiş gibi döndürüyordu.)
    /// connectionString biçimi: "host:port" veya "host:port/topic-filtresi".
    /// </summary>
    private async Task<List<TagDefinition>> ScanMqttTopicsAsync(
        string connectionString,
        string adapterInstanceId,
        CancellationToken ct)
    {
        var (host, port, topicFilter) = ParseMqttConnection(connectionString);
        var observed = new Dictionary<string, double?>(StringComparer.Ordinal);

        _logger.LogInformation(
            "MQTT kesif: {Host}:{Port} uzerinde '{Filter}' dinleniyor ({Seconds}sn).",
            host, port, topicFilter, MqttListenSeconds);

        IMqttClient? client = null;
        try
        {
            client = new MqttFactory().CreateMqttClient();

            client.ApplicationMessageReceivedAsync += args =>
            {
                var topic = args.ApplicationMessage.Topic;
                if (!string.IsNullOrEmpty(topic))
                {
                    var payload = args.ApplicationMessage.ConvertPayloadToString();
                    observed[topic] =
                        double.TryParse(payload, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                            ? v
                            : null;

                    _progress.CurrentAddress = topic;
                    _progress.TotalScanned = observed.Count;
                    _progress.TagsDiscovered = observed.Count;
                }

                return Task.CompletedTask;
            };

            var options = new MqttClientOptionsBuilder()
                .WithTcpServer(host, port)
                .WithClientId($"edge-discovery-{Guid.NewGuid():N}")
                .WithCleanSession()
                .Build();

            await client.ConnectAsync(options, ct).ConfigureAwait(false);
            await client.SubscribeAsync(topicFilter, MqttQualityOfServiceLevel.AtMostOnce, ct)
                .ConfigureAwait(false);

            // Retained mesajlar hemen gelir; periyodik yayınları yakalamak için bekle.
            await Task.Delay(TimeSpan.FromSeconds(MqttListenSeconds), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _progress.Errors++;
            _progress.ErrorMessage =
                $"MQTT broker'a bağlanılamadı ({host}:{port}): {ex.Message}";
            _logger.LogError(ex, "MQTT kesif hatasi: {Host}:{Port}", host, port);
        }
        finally
        {
            if (client is not null)
            {
                try { await client.DisconnectAsync(cancellationToken: CancellationToken.None); }
                catch { /* yok say */ }
                client.Dispose();
            }
        }

        if (observed.Count == 0 && _progress.ErrorMessage is null)
        {
            _progress.ErrorMessage =
                $"'{topicFilter}' filtresinde {MqttListenSeconds} saniye boyunca hiç mesaj yayınlanmadı. " +
                "Cihazların veri gönderdiğinden emin olun veya dinleme filtresini genişletin.";
        }

        return observed
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new TagDefinition
            {
                TagId = kv.Key,
                Name = kv.Key.Split('/').LastOrDefault() ?? kv.Key,
                Description = "MQTT konusu (canlı dinleme ile keşfedildi)",
                Address = kv.Key,
                Unit = "",
                Enabled = true,
                DataType = kv.Value is not null ? "double" : "string",
                Protocol = AdapterTypeKey.Mqtt,
                AdapterInstance = adapterInstanceId
            })
            .ToList();
    }

    /// <summary>"host:port" veya "host:port/filtre" biçimini çözümler.</summary>
    private static (string Host, int Port, string TopicFilter) ParseMqttConnection(string connectionString)
    {
        var host = "mosquitto";
        var port = 1883;
        var filter = "#";

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var value = connectionString.Trim();

            var slash = value.IndexOf('/');
            if (slash >= 0)
            {
                var candidate = value[(slash + 1)..];
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    filter = candidate;
                }
                value = value[..slash];
            }

            var colon = value.LastIndexOf(':');
            if (colon > 0)
            {
                if (int.TryParse(value[(colon + 1)..], out var parsedPort) && parsedPort is > 0 and <= 65535)
                {
                    port = parsedPort;
                }
                host = value[..colon];
            }
            else if (value.Length > 0)
            {
                host = value;
            }
        }

        return (host, port, filter);
    }

    // --- OPC UA tarayici (gercek sunucuya baglanir) ---

    /// <summary>
    /// OPC UA node taramasi: Gerek OPC UA sunucusuna baglanir ve
    /// Objects klasorundeki degisken dugumleri tarar.
    /// connectionString formati: "host:port" (orn: "opc-plc:50000")
    /// </summary>
    private async Task<List<TagDefinition>> ScanOpcUaNodesAsync(
        string connectionString,
        string adapterInstanceId,
        CancellationToken ct)
    {
        var result = new List<TagDefinition>();
        var endpointUrl = ResolveOpcUaEndpoint(connectionString);
        _logger.LogInformation("OPC UA kesif baslatiliyor: {Endpoint}", endpointUrl);

        Session? session = null;
        ApplicationInstance? app = null;

        try
        {
            var appConfig = CreateDiscoveryAppConfig(_allowDevelopmentTrust);
            await appConfig.ValidateAsync(ApplicationType.Client, ct).ConfigureAwait(false);

            appConfig.CertificateValidator.CertificateValidation += (validator, e) =>
            {
                _logger.LogDebug("OPC UA kesif: Otomatik sertifika kabulu — {Subject}",
                    e.Certificate?.Subject);
                e.Accept = _allowDevelopmentTrust;
            };

            app = new ApplicationInstance(appConfig, _opcTelemetry);
            bool hasCert;
            try
            {
                hasCert = await app.CheckApplicationInstanceCertificatesAsync(false, 2048, ct)
                    .ConfigureAwait(false);

                if (hasCert)
                {
                    _logger.LogInformation("OPC UA kesif: İstemci sertifikası hazır (2048-bit).");
                }
                else
                {
                    _logger.LogWarning("OPC UA kesif: İstemci sertifikası oluşturulamadı.");
                }
            }
            catch (Exception certEx)
            {
                _logger.LogWarning(certEx, "OPC UA kesif: Sertifika kontrolu yapilamadi, devam ediliyor.");
                hasCert = false;
            }

            // Robust endpoint seçimi: None → Basic256Sha256 → Basic128Rsa15
            var configuredEndpoint = await SelectBestEndpointAsync(appConfig, endpointUrl, ct).ConfigureAwait(false);
            if (configuredEndpoint is null)
            {
                throw new InvalidOperationException(
                    $"OPC UA kesif: Uygun uç nokta bulunamadı ({endpointUrl})");
            }

            session = (Session)await new DefaultSessionFactory(_opcTelemetry).CreateAsync(
                appConfig,
                configuredEndpoint,
                false,
                false,
                "EdgeGateway-Discovery",
                30000,
                new UserIdentity(new AnonymousIdentityToken()),
                null).ConfigureAwait(false);

            _logger.LogInformation(
                "OPC UA kesif: Baglanti basarili, node taramasi basliyor.");

            var objectsNodeId = ObjectIds.ObjectsFolder;
            await foreach (var tag in BrowseVariableNodesAsync(session, objectsNodeId, adapterInstanceId, ct))
            {
                _progress.TotalScanned++;
                _progress.TagsDiscovered++;
                _progress.CurrentAddress = tag.Address ?? tag.TagId;
                result.Add(tag);
            }

            // Keşfedilen düğümlerin gerçek veri tiplerini tek toplu okuma ile doldur.
            await ResolveDataTypesAsync(session, result, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC UA kesif hatasi: {Endpoint}", endpointUrl);
            _progress.Errors++;
            _progress.ErrorMessage = ex.Message;

            // A failed OPC UA negotiation is not discovery. Never substitute
            // tags from another configured instance.
        }
        finally
        {
            if (session is not null)
            {
                try
                {
                    await session.CloseAsync(ct).ConfigureAwait(false);
                    session.Dispose();
                }
                catch { /* ignore */ }
            }

            if (app is not null)
            {
                try { await app.StopAsync().ConfigureAwait(false); }
                catch { /* ignore */ }
            }
        }

        return result;
    }

    /// <summary>
    /// OPC UA sunucu adresini cozumler.
    /// connectionString bossa veya sadece host:port formatindaysa tam URL'ye cevirir.
    /// </summary>
    private static string ResolveOpcUaEndpoint(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return "opc.tcp://127.0.0.1:4840";

        if (connectionString.StartsWith("opc.tcp://", StringComparison.OrdinalIgnoreCase))
            return connectionString;

        return $"opc.tcp://{connectionString}";
    }

    /// <summary>
    /// Discovery tarayicisi icin hafif bir OPC UA ApplicationConfiguration olusturur.
    /// </summary>
    private static ApplicationConfiguration CreateDiscoveryAppConfig(bool allowDevelopmentTrust)
    {
        var pkiRoot = Path.Combine(GatewayPaths.CertificatesDirectory, "discovery");
        foreach (var store in new[] { "own", "trusted", "issuers", "rejected" })
        {
            Directory.CreateDirectory(Path.Combine(pkiRoot, store));
        }

        return new ApplicationConfiguration
        {
            ApplicationName = "EdgeGateway-Discovery",
            ApplicationUri = "urn:edgegateway:discovery",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pkiRoot, "own"),
                    SubjectName = "CN=EdgeGateway-Discovery,O=EdgeGateway,C=DE"
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pkiRoot, "trusted")
                },
                TrustedIssuerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pkiRoot, "issuers")
                },
                RejectedCertificateStore = new CertificateStoreIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(pkiRoot, "rejected")
                },
                AutoAcceptUntrustedCertificates = allowDevelopmentTrust
            },
            TransportConfigurations = new TransportConfigurationCollection(),
            TransportQuotas = new TransportQuotas { OperationTimeout = 30000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 30000 }
        };
    }

    /// <summary>
    /// OPC UA sunucusundaki degisken dugumleri recursive olarak tarar.
    /// Max 500 node ile sinirlidir.
    /// </summary>
    private async IAsyncEnumerable<TagDefinition> BrowseVariableNodesAsync(
        Session session,
        NodeId startNodeId,
        string adapterInstanceId,
        [EnumeratorCancellation] CancellationToken ct,
        int maxNodes = 500)
    {
        var nodesToBrowse = new Queue<NodeId>();
        nodesToBrowse.Enqueue(startNodeId);

        // OPC UA sunucusunun kendi teşhis ağacı (Server klasörü) yüzlerce değişken
        // içerir ve süreç etiketi değildir. Atlanmazsa node bütçesinin yarısından
        // fazlasını yiyip gerçek PLC etiketlerinin bulunmasını engeller.
        var visited = new HashSet<NodeId> { ObjectIds.Server };
        int totalBrowsed = 0;

        while (nodesToBrowse.Count > 0 && totalBrowsed < maxNodes)
        {
            ct.ThrowIfCancellationRequested();

            var currentNode = nodesToBrowse.Dequeue();
            if (!visited.Add(currentNode))
                continue;

            _progress.CurrentAddress = currentNode.ToString();

            ReferenceDescriptionCollection? references;
            try
            {
                var browseResponse = await session.BrowseAsync(
                    null,
                    null,
                    currentNode,
                    0u,
                    BrowseDirection.Forward,
                    ReferenceTypeIds.HierarchicalReferences,
                    true,
                    (uint)NodeClass.Variable | (uint)NodeClass.Object,
                    ct).ConfigureAwait(false);
                references = browseResponse.Item3;

                if (references is null || references.Count == 0)
                    continue;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "OPC UA kesif: {Node} taranirken hata", currentNode);
                continue;
            }

            foreach (var reference in references)
            {
                ct.ThrowIfCancellationRequested();

                if (totalBrowsed >= maxNodes) yield break;

                var nodeId = ExpandedNodeId.ToNodeId(
                    reference.NodeId, session.NamespaceUris);
                if (nodeId == NodeId.Null)
                    continue;

                if (reference.NodeClass == NodeClass.Variable)
                {
                    totalBrowsed++;
                    var displayName = reference.DisplayName?.Text
                        ?? reference.BrowseName?.Name
                        ?? nodeId.ToString();
                    var nodeIdStr = nodeId.ToString();

                    yield return new TagDefinition
                    {
                        TagId = nodeIdStr,
                        Name = displayName,
                        Description = $"OPC UA Variable — {reference.BrowseName?.Name ?? nodeIdStr}",
                        Address = nodeIdStr,
                        Unit = "",
                        Enabled = true,
                        DataType = "float",
                        // Bu iki alan, içe aktarım sonrası etiketin OPC UA adaptörüne
                        // bağlanmasını sağlar (AdapterTagSynchronizer eşleştirmesi).
                        Protocol = AdapterTypeKey.OpcUa,
                        AdapterInstance = adapterInstanceId
                    };
                }
                else if (reference.NodeClass == NodeClass.Object)
                {
                    nodesToBrowse.Enqueue(nodeId);
                }
            }

            await Task.Delay(2, ct);
        }
    }

    /// <summary>
    /// Keşfedilen düğümlerin Value niteliğini tek bir toplu Read çağrısıyla okur ve
    /// her etiketin <see cref="TagDefinition.DataType"/> alanını gerçek CLR tipine göre
    /// doldurur. Okuma başarısız olursa etiketler varsayılan tiple kalır.
    /// </summary>
    private async Task ResolveDataTypesAsync(
        Session session,
        List<TagDefinition> tags,
        CancellationToken cancellationToken)
    {
        if (tags.Count == 0) return;

        // Sunucular Read için işlem sınırı uygular (MaxNodesPerRead, tipik 1000'in
        // altında). Tek seferde 500 düğüm istemek BadTooManyOperations ile
        // reddedilebildiğinden okuma parçalara bölünür.
        const int chunkSize = 100;
        var resolved = 0;

        for (var offset = 0; offset < tags.Count; offset += chunkSize)
        {
            var chunk = tags.GetRange(offset, Math.Min(chunkSize, tags.Count - offset));

            try
            {
                // NodeId.Parse: "ns=4;i=6249" biçimini DOĞRU çözer. new NodeId(string)
                // ise metni namespace 0'da bir String identifier sanar ve okuma başarısız olur.
                var readIds = new ReadValueIdCollection(chunk.Select(tag => new ReadValueId
                {
                    NodeId = NodeId.Parse(tag.Address),
                    AttributeId = Attributes.Value
                }));

                var readResponse = await session.ReadAsync(
                    null,
                    0,
                    TimestampsToReturn.Neither,
                    readIds,
                    cancellationToken).ConfigureAwait(false);
                var values = readResponse.Results;

                if (values is null) continue;

                for (var i = 0; i < chunk.Count && i < values.Count; i++)
                {
                    var dataValue = values[i];
                    if (dataValue is null || StatusCode.IsBad(dataValue.StatusCode)) continue;

                    var value = dataValue.Value;
                    if (value is not null)
                    {
                        chunk[i].DataType = MapClrTypeToDataType(value);
                        resolved++;
                    }
                }
            }
            catch (Exception ex)
            {
                // Veri tipi çözümlemesi en iyi çaba (best-effort) işlemidir; keşfi bozmaz.
                _logger.LogWarning(ex,
                    "OPC UA kesif: {Offset}-{End} araligindaki veri tipleri cozumlenemedi.",
                    offset, offset + chunk.Count);
            }
        }

        _logger.LogInformation(
            "OPC UA kesif: {Resolved}/{Total} etiketin veri tipi sunucudan cozumlendi.",
            resolved, tags.Count);
    }

    /// <summary>OPC UA'dan okunan CLR değerini ağ geçidi veri tipi adına çevirir.</summary>
    private static string MapClrTypeToDataType(object value) => value switch
    {
        double => "double",
        float => "float",
        short => "int16",
        ushort => "uint16",
        int => "int32",
        uint => "uint32",
        long => "int64",
        ulong => "uint64",
        byte => "byte",
        sbyte => "sbyte",
        bool => "bool",
        string => "string",
        DateTime => "datetime",
        _ => "float"
    };

    // --- Yardımcı endpoint seçimi (OpcUaAdapter ile aynı strateji) ---

    /// <summary>
    /// Sağlam uç nokta seçimi: None → Basic256Sha256 → Basic128Rsa15 → ilk bulunan.
    /// </summary>
    private async Task<ConfiguredEndpoint?> SelectBestEndpointAsync(
        ApplicationConfiguration appConfig,
        string endpointUrl,
        CancellationToken cancellationToken)
    {
        var endpointConfig = EndpointConfiguration.Create(appConfig);
        var endpointDescription = await DiscoverBestEndpointDescriptionAsync(endpointUrl, cancellationToken)
            .ConfigureAwait(false);

        if (endpointDescription is null)
        {
            _logger.LogError("OPC UA kesif: {Endpoint} için uç nokta keşfi başarısız.", endpointUrl);
            return null;
        }

        _logger.LogInformation(
            "OPC UA kesif: Seçilen uç nokta — {SecurityPolicy}, {SecurityMode}",
            endpointDescription.SecurityPolicyUri ?? "None",
            endpointDescription.SecurityMode);

        return new ConfiguredEndpoint(null, endpointDescription, endpointConfig);
    }

    /// <summary>
    /// Sunucudaki uç noktaları keşfeder ve tercih sırasına göre en uygun olanı seçer:
    /// None → Basic256Sha256 → Basic128Rsa15 → ilk bulunan.
    /// </summary>
    private async Task<EndpointDescription?> DiscoverBestEndpointDescriptionAsync(
        string endpointUrl,
        CancellationToken cancellationToken)
    {
        var preferredSecurityPolicies = new[]
        {
            SecurityPolicies.None,
            SecurityPolicies.Basic256Sha256,
            SecurityPolicies.Basic128Rsa15,
        };

        using var discoveryClient = await DiscoveryClient.CreateAsync(
            new Uri(endpointUrl),
            _opcTelemetry,
            DiagnosticsMasks.None,
            cancellationToken).ConfigureAwait(false);
        var discoveredEndpoints = await discoveryClient
            .GetEndpointsAsync(null, cancellationToken)
            .ConfigureAwait(false);

        if (discoveredEndpoints is null || discoveredEndpoints.Count == 0)
            return null;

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

        return discoveredEndpoints[0];
    }

    private static string ConnectionString(AdapterInstanceRecord instance, string protocol) => protocol switch
    {
        AdapterTypeKey.OpcUa => $"opc.tcp://{instance.Host}:{instance.Port}",
        AdapterTypeKey.Modbus => $"{instance.Host}:{instance.Port}/40001-40100",
        AdapterTypeKey.Mqtt => $"{instance.Host}:{instance.Port}/{(string.IsNullOrWhiteSpace(instance.TopicFilter) ? "#" : instance.TopicFilter)}",
        _ => $"{instance.Host}:{instance.Port}"
    };

    /// <summary>"ns=3;s=FastUInt1" / "i=2258" biçimli bir OPC UA NodeId mi?</summary>
    private static bool LooksLikeOpcUaNodeId(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        return address.StartsWith("ns=", StringComparison.OrdinalIgnoreCase)
            || address.StartsWith("i=", StringComparison.OrdinalIgnoreCase)
            || address.StartsWith("s=", StringComparison.OrdinalIgnoreCase)
            || address.StartsWith("g=", StringComparison.OrdinalIgnoreCase)
            || address.StartsWith("b=", StringComparison.OrdinalIgnoreCase);
    }
}
