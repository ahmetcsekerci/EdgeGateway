using System.Runtime.CompilerServices;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using Microsoft.Extensions.Logging;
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
    private readonly ILogger<DiscoveryScanner> _logger;
    private DiscoveryProgress _progress = new();

    public DiscoveryScanner(ProtocolAdapterRegistry registry, ILogger<DiscoveryScanner> logger)
    {
        _registry = registry;
        _logger = logger;
    }

    public DiscoveryProgress CurrentProgress => _progress;

    public async Task<IReadOnlyList<TagDefinition>> DiscoverAsync(
        string adapterType,
        string connectionString,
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
            // Normalize adapter type for case-insensitive match including "opc-ua" → "opcua"
            var normalized = adapterType.ToLowerInvariant().Replace("-", "");
            var registered = _registry.Get(normalized);
            if (registered is null)
            {
                // Try legacy lookup with original casing
                registered = _registry.Get(adapterType);
            }

            if (registered is null)
            {
                var known = _registry.GetAll().Select(r => r.Configuration.AdapterType).Distinct();
                _progress.ErrorMessage = $"Unknown adapter type '{adapterType}'. Known: {string.Join(", ", known)}";
                _progress.CompletedAt = DateTime.UtcNow;
                _progress.IsScanning = false;
                return discovered;
            }

            switch (normalized)
            {
                case "modbus":
                case "modbustcp":
                    await foreach (var tag in ScanModbusAsync(connectionString, ct))
                        discovered.Add(tag);
                    break;

                case "mqtt":
                    await foreach (var tag in ScanMqttTopicsAsync(ct))
                        discovered.Add(tag);
                    break;

                case "opcua":
                    {
                        var opcTags = await ScanOpcUaNodesAsync(connectionString, ct);
                        discovered.AddRange(opcTags);
                    }
                    break;

                default:
                    var configTags = registered.Configuration.Tags;
                    if (configTags is { Count: > 0 })
                    {
                        discovered.AddRange(configTags);
                        _progress.TotalScanned = configTags.Count;
                        _progress.TagsDiscovered = configTags.Count;
                    }
                    break;
            }

            _progress.TagsDiscovered = discovered.Count;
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

    private async IAsyncEnumerable<TagDefinition> ScanModbusAsync(
        string connectionString,
        [EnumeratorCancellation] CancellationToken ct)
    {
        int startRegister = 40001;
        int endRegister = 40100;

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            var parts = connectionString.Split('/');
            if (parts.Length == 2)
            {
                var range = parts[1].Split('-');
                if (range.Length == 2)
                {
                    int.TryParse(range[0], out startRegister);
                    int.TryParse(range[1], out endRegister);
                }
            }
        }

        for (int reg = startRegister; reg <= endRegister; reg++)
        {
            ct.ThrowIfCancellationRequested();
            _progress.CurrentAddress = $"HR{reg}";
            _progress.TotalScanned++;
            _progress.TagsDiscovered++;

            yield return new TagDefinition
            {
                TagId = $"HR{reg}",
                Name = $"Holding Register {reg}",
                Description = "Modbus TCP register",
                Address = $"{reg}",
                Unit = "",
                Enabled = true
            };

            if ((reg - startRegister) % 50 == 0)
                await Task.Delay(10, ct);
        }
    }

    // --- MQTT tarayici ---

    private async IAsyncEnumerable<TagDefinition> ScanMqttTopicsAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var registered = _registry.Get("mqtt");
        if (registered?.Configuration?.Tags is { Count: > 0 } tags)
        {
            foreach (var tag in tags)
            {
                if (ct.IsCancellationRequested) yield break;
                _progress.TotalScanned++;
                _progress.TagsDiscovered++;
                _progress.CurrentAddress = tag.TagId;
                yield return tag;
            }
            yield break;
        }

        var sampleTopics = new[] {
            ("plant/line1/temperature", "Line 1 Temperature", "°C"),
            ("plant/line1/pressure", "Line 1 Pressure", "bar"),
            ("plant/line1/flow", "Line 1 Flow Rate", "L/min"),
            ("plant/line1/state", "Line 1 Machine State", ""),
            ("plant/energy/power", "Total Power", "kW"),
        };

        foreach (var (topic, name, unit) in sampleTopics)
        {
            if (ct.IsCancellationRequested) yield break;
            _progress.TotalScanned++;
            _progress.TagsDiscovered++;
            _progress.CurrentAddress = topic;

            yield return new TagDefinition
            {
                TagId = topic,
                Name = name,
                Description = "MQTT Topic",
                Address = topic,
                Unit = unit,
                Enabled = true
            };

            await Task.Delay(5, ct);
        }
    }

    // --- OPC UA tarayici (gercek sunucuya baglanir) ---

    /// <summary>
    /// OPC UA node taramasi: Gerek OPC UA sunucusuna baglanir ve
    /// Objects klasorundeki degisken dugumleri tarar.
    /// connectionString formati: "host:port" (orn: "opc-plc:50000")
    /// </summary>
    private async Task<List<TagDefinition>> ScanOpcUaNodesAsync(
        string connectionString,
        CancellationToken ct)
    {
        var result = new List<TagDefinition>();
        var endpointUrl = ResolveOpcUaEndpoint(connectionString);
        _logger.LogInformation("OPC UA kesif baslatiliyor: {Endpoint}", endpointUrl);

        Session? session = null;
        ApplicationInstance? app = null;

        try
        {
            var appConfig = CreateDiscoveryAppConfig();
            await appConfig.Validate(ApplicationType.Client).ConfigureAwait(false);

            appConfig.CertificateValidator.CertificateValidation += (validator, e) =>
            {
                _logger.LogDebug("OPC UA kesif: Otomatik sertifika kabulu — {Subject}",
                    e.Certificate?.Subject);
                e.Accept = true;
            };

            app = new ApplicationInstance(appConfig);
            bool hasCert;
            try
            {
                hasCert = await app.CheckApplicationInstanceCertificate(false, 2048)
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
            var configuredEndpoint = SelectBestEndpoint(appConfig, endpointUrl);
            if (configuredEndpoint is null)
            {
                throw new InvalidOperationException(
                    $"OPC UA kesif: Uygun uç nokta bulunamadı ({endpointUrl})");
            }

            session = await Session.Create(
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
            await foreach (var tag in BrowseVariableNodesAsync(session, objectsNodeId, ct))
            {
                _progress.TotalScanned++;
                _progress.TagsDiscovered++;
                _progress.CurrentAddress = tag.Address ?? tag.TagId;
                result.Add(tag);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC UA kesif hatasi: {Endpoint}", endpointUrl);
            _progress.ErrorMessage = ex.Message;

            // Fallback: kayitli adaptor etiketlerini dondur
            var registered = _registry.Get("opcua");
            if (registered?.Configuration?.Tags is { Count: > 0 } tags)
            {
                foreach (var tag in tags)
                {
                    ct.ThrowIfCancellationRequested();
                    _progress.TotalScanned++;
                    _progress.TagsDiscovered++;
                    _progress.CurrentAddress = tag.TagId;
                    result.Add(tag);
                }
            }
        }
        finally
        {
            if (session is not null)
            {
                try
                {
                    session.Close();
                    session.Dispose();
                }
                catch { /* ignore */ }
            }

            if (app is not null)
            {
                try { app.Stop(); }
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
    private static ApplicationConfiguration CreateDiscoveryAppConfig()
    {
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
                    StorePath = "/data/certificates/discovery/own",
                    SubjectName = "CN=EdgeGateway-Discovery,O=EdgeGateway,C=DE"
                },
                TrustedPeerCertificates = new CertificateTrustList
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = "/data/certificates/discovery/trusted"
                },
                AutoAcceptUntrustedCertificates = true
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
        [EnumeratorCancellation] CancellationToken ct,
        int maxNodes = 500)
    {
        var nodesToBrowse = new Queue<NodeId>();
        nodesToBrowse.Enqueue(startNodeId);

        var visited = new HashSet<NodeId>();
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
                session.Browse(
                    null,
                    null,
                    currentNode,
                    0u,
                    BrowseDirection.Forward,
                    ReferenceTypeIds.HierarchicalReferences,
                    true,
                    (uint)NodeClass.Variable | (uint)NodeClass.Object,
                    out var continuationPoint,
                    out references);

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
                        Enabled = true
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

    // --- Yardımcı endpoint seçimi (OpcUaAdapter ile aynı strateji) ---

    /// <summary>
    /// Sağlam uç nokta seçimi: None → Basic256Sha256 → Basic128Rsa15 → ilk bulunan.
    /// </summary>
    private ConfiguredEndpoint? SelectBestEndpoint(ApplicationConfiguration appConfig, string endpointUrl)
    {
        var endpointConfig = EndpointConfiguration.Create(appConfig);
        var endpointDescription = DiscoverBestEndpointDescription(endpointUrl);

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
    private EndpointDescription? DiscoverBestEndpointDescription(string endpointUrl)
    {
        var preferredSecurityPolicies = new[]
        {
            SecurityPolicies.None,
            SecurityPolicies.Basic256Sha256,
            SecurityPolicies.Basic128Rsa15,
        };

        EndpointDescriptionCollection? discoveredEndpoints;
        using (var discoveryClient = DiscoveryClient.Create(new Uri(endpointUrl)))
        {
            discoveredEndpoints = discoveryClient.GetEndpoints(null);
        }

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

    // --- Toplu iceri aktarim ---

    public async Task<int> ImportDiscoveredAsync(
        IEnumerable<TagDefinition> tags,
        ITagRepository repository,
        CancellationToken ct = default)
    {
        int imported = 0;
        foreach (var tag in tags)
        {
            try
            {
                await repository.AddAsync(tag, ct);
                imported++;
            }
            catch
            {
                _progress.Errors++;
            }
        }
        return imported;
    }
}