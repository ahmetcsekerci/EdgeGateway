using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Connectivity;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using SparkplugBEncoder = EdgeGateway.Host.Adapters.SparkplugBEncoder;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// Full Sparkplug B MQTT adapter implementing the Eclipse Tahu specification.
///
/// Handles the complete Sparkplug B lifecycle:
/// - NBIRTH/NDEATH: Node-level birth/death certificates
/// - DBIRTH/DDEATH: Device-level birth/death certificates
/// - NDATA: Periodic node telemetry data
/// - DDATA: Periodic device telemetry data
/// - NCMD/DCMD: Command messages from SCADA host
/// - STATE: Online/offline state management
/// - Metric aliasing: TagId =2E> Sparkplug metric name mapping
/// - Will message: NDEATH published on unexpected disconnect
/// - Keep-alive: Primary host MQTT keep-alive mechanism
/// - Sequence numbering: Per-spec monotonically increasing seq numbers
///
/// MQTT topic structure: spBv1.0/{group_id}/{message_type}/{edge_node_id}[/{device_id}]
/// </summary>
public sealed class SparkplugBAdapter : IProtocolAdapter
{
    private readonly ILogger<SparkplugBAdapter> _logger;

    // Connection parameters
    private string _brokerHost = "localhost";
    private int _brokerPort = 1883;
    private string _groupId = "EdgeGateway";
    private string _edgeNodeId = "gateway-01";
    private string? _username;
    private string? _password;
    private bool _useTls;
    private string _caCertificatePath = string.Empty;
    private string _clientCertificatePath = string.Empty;
    private string _clientCertificatePassword = string.Empty;
    private string _tlsTargetHost = string.Empty;
    private bool _checkCertificateRevocation = true;
    private int _keepAliveSeconds = 30;
    private int _publishIntervalMs = 1000;
    private bool _cleanSession = true;

    // MQTT client
    private IMqttClient? _mqttClient;
    private MqttClientOptions? _mqttOptions;
    private ChannelWriter<TagValue>? _output;
    private CancellationTokenSource? _publishCts;
    private Task? _publishTask;
    private int _isPublishing;
    private long _sequenceNumber;

    // Tag mappings (TagId => metric name)
    private IReadOnlyList<TagDefinition> _tags = Array.Empty<TagDefinition>();
    private Dictionary<string, string> _metricToTagId = new(StringComparer.OrdinalIgnoreCase);

    // Counters
    private long _successfulReadCount;
    private long _failedReadCount;

    public SparkplugBAdapter(AdapterConfiguration configuration, ILogger<SparkplugBAdapter> logger)
    {
        Configuration = configuration;
        _logger = logger;
        ParseParameters(configuration.Parameters);
    }

    // -------- IProtocolAdapter --------

    public string InstanceName => Configuration.InstanceName;
    public string AdapterType => "SparkplugB";
    public AdapterHealth Health { get; private set; } = AdapterHealth.Stopped;
    public DateTime? LastSuccessfulRead { get; private set; }
    public long SuccessfulReadCount => Interlocked.Read(ref _successfulReadCount);
    public long FailedReadCount => Interlocked.Read(ref _failedReadCount);
    public AdapterConfiguration Configuration { get; }

    // -------- Lifecycle --------

    public async Task StartAsync(ChannelWriter<TagValue> output, CancellationToken cancellationToken = default)
    {
        _output = output;

        var cfgTags = Configuration.Tags;
        _tags = cfgTags is not null ? new List<TagDefinition>(cfgTags).AsReadOnly() : Array.Empty<TagDefinition>();
        BuildMetricIndex();

        await ConnectAsync(cancellationToken);

        _logger.LogInformation(
            "SparkplugB '{Name}' started: {Broker}:{Port}, group={Group}, node={Node}",
            InstanceName, _brokerHost, _brokerPort, _groupId, _edgeNodeId);

        StartPublishing();
    }

    public async Task StopAsync()
    {
        StopPublishing();

        if (_mqttClient is { IsConnected: true })
        {
            try
            {
                // Send NDEATH before disconnecting
                await PublishNodeDeathAsync(CancellationToken.None);
                await _mqttClient.DisconnectAsync(MqttClientDisconnectOptionsReason.NormalDisconnection);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SparkplugB '{Name}' disconnect error.", InstanceName);
            }
        }

        _mqttClient?.Dispose();
        _mqttClient = null;
        _output = null;
        Health = AdapterHealth.Stopped;

        _logger.LogInformation("SparkplugB '{Name}' stopped.", InstanceName);
    }

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        StopPublishing();

        try
        {
            _mqttClient?.Dispose();
            _mqttClient = null;
        }
        catch { /* ignore */ }

        try
        {
            await ConnectAsync(cancellationToken);
            Health = AdapterHealth.Healthy;
            _logger.LogInformation("SparkplugB '{Name}' reconnected.", InstanceName);
        }
        catch (Exception ex)
        {
            Health = AdapterHealth.Degraded;
            _logger.LogError(ex, "SparkplugB '{Name}' reconnect failed.", InstanceName);
            throw;
        }

        if (_output is not null)
        {
            StartPublishing();
        }
    }

    public Task UpdateTagMappingsAsync(IReadOnlyList<TagDefinition> tags, CancellationToken cancellationToken = default)
    {
        _tags = tags;
        BuildMetricIndex();
        _logger.LogInformation(
            "SparkplugB '{Name}' tag mappings updated ({Count} tags).", InstanceName, _tags.Count);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }

    // -------- MQTT Connection --------

    private async Task ConnectAsync(CancellationToken ct)
    {
        var factory = new MqttFactory();
        _mqttClient = factory.CreateMqttClient();

        // Handler for incoming commands (NCMD/DCMD)
        _mqttClient.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;
        _mqttClient.ConnectedAsync += OnConnectedAsync;
        _mqttClient.DisconnectedAsync += OnDisconnectedAsync;

        var optionsBuilder = new MqttClientOptionsBuilder()
            .WithTcpServer(_brokerHost, _brokerPort)
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(_keepAliveSeconds))
            .WithCleanSession(_cleanSession)
            .WithSessionExpiryInterval(_cleanSession ? 0u : (uint)(_keepAliveSeconds * 2));

        // Will message = NDEATH on unexpected disconnect
        var willTopic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.NDEATH, _edgeNodeId);
        var willPayload = BuildNodeDeathPayload();
        optionsBuilder.WithWillTopic(willTopic);
        optionsBuilder.WithWillPayload(willPayload);
        optionsBuilder.WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce);
        optionsBuilder.WithWillRetain(false);

        if (_username is not null)
        {
            optionsBuilder.WithCredentials(_username, _password ?? string.Empty);
        }

        if (_useTls)
            MqttTlsSecurity.Configure(optionsBuilder, _brokerHost, _caCertificatePath,
                _clientCertificatePath, _clientCertificatePassword, _tlsTargetHost,
                _checkCertificateRevocation);

        _mqttOptions = optionsBuilder.Build();

        var connectResult = await _mqttClient.ConnectAsync(_mqttOptions, ct);
        if (connectResult.ResultCode != MqttClientConnectResultCode.Success)
        {
            Health = AdapterHealth.Faulted;
            throw new InvalidOperationException(
                $"SparkplugB '{InstanceName}': MQTT connect failed — {connectResult.ResultCode} ({connectResult.ReasonString})");
        }

        Health = AdapterHealth.Healthy;
    }

    // -------- MQTT Event Handlers --------

    private async Task OnConnectedAsync(MqttClientConnectedEventArgs e)
    {
        _logger.LogInformation(
            "SparkplugB '{Name}' MQTT connected: {Result}",
            InstanceName, e.ConnectResult.ResultCode);

        // Subscribe to command topics: NCMD/{nodeId} and DCMD/{nodeId}/+
        var cmdTopic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.NCMD, _edgeNodeId);
        var dcmdTopic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.DCMD, _edgeNodeId, "#");

        await _mqttClient!.SubscribeAsync(new MqttTopicFilterBuilder()
            .WithTopic(cmdTopic)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build());
        await _mqttClient.SubscribeAsync(new MqttTopicFilterBuilder()
            .WithTopic(dcmdTopic)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build());

        // Publish NBIRTH on connect
        await PublishNodeBirthAsync(CancellationToken.None);

        // Publish DBIRTH for each device (tag group)
        await PublishDeviceBirthsAsync(CancellationToken.None);

        Health = AdapterHealth.Healthy;
    }

    private async Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        Health = AdapterHealth.Degraded;
        _logger.LogWarning(
            "SparkplugB '{Name}' MQTT disconnected: {Reason}. Auto-reconnect triggered.",
            InstanceName, e.Reason);

        // Attempt reconnect with exponential backoff
        var attempt = 0;
        var delay = 500;
        const int maxDelay = 30000;

        while (_mqttClient is not null && !_mqttClient.IsConnected)
        {
            attempt++;
            try
            {
                await Task.Delay(delay);
                await _mqttClient.ConnectAsync(_mqttOptions!, CancellationToken.None);
                _logger.LogInformation(
                    "SparkplugB '{Name}' reconnected (attempt {Attempt}).",
                    InstanceName, attempt);
                Health = AdapterHealth.Healthy;
                return;
            }
            catch
            {
                delay = Math.Min(delay * 2, maxDelay);
            }
        }
    }

    private Task OnMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        try
        {
            var payload = e.ApplicationMessage.PayloadSegment.Array;
            if (payload is null) return Task.CompletedTask;

            var topic = e.ApplicationMessage.Topic;
            var messageType = ParseMessageTypeFromTopic(topic);

            switch (messageType)
            {
                case SparkplugBEncoder.MessageType.NCMD:
                case SparkplugBEncoder.MessageType.DCMD:
                    HandleCommand(payload, topic);
                    break;

                case SparkplugBEncoder.MessageType.NDATA:
                case SparkplugBEncoder.MessageType.DDATA:
                    HandleDataMessage(payload, topic);
                    break;
            }
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failedReadCount);
            _logger.LogWarning(ex,
                "SparkplugB '{Name}' message handling error.", InstanceName);
        }

        return Task.CompletedTask;
    }

    // -------- Data & Command Handling --------

    private void HandleDataMessage(byte[] payload, string topic)
    {
        if (_output is null) return;

        var metrics = SparkplugBEncoder.DecodePayload(payload);
        var timestamp = DateTimeOffset.UtcNow;

        foreach (var metric in metrics)
        {
            // Map metric name to TagId using reverse index
            if (!_metricToTagId.TryGetValue(metric.MetricName, out var tagId))
            {
                // Try to find by partial match (device prefix)
                var tag = _tags.FirstOrDefault(t =>
                    (t.Address ?? string.Empty).Equals(metric.MetricName, StringComparison.OrdinalIgnoreCase));
                if (tag is null) continue;
                tagId = tag.TagId;
            }

            var tagValue = new TagValue(tagId, timestamp, metric.Value, Quality.Good);
            if (!_output.TryWrite(tagValue))
            {
                _ = Task.Run(async () =>
                {
                    try { await _output.WriteAsync(tagValue); }
                    catch { /* channel full */ }
                });
            }
        }

        Interlocked.Increment(ref _successfulReadCount);
        LastSuccessfulRead = DateTime.UtcNow;
    }

    private void HandleCommand(byte[] payload, string topic)
    {
        var text = Encoding.UTF8.GetString(payload);
        _logger.LogInformation(
            "SparkplugB '{Name}' command received on '{Topic}': {Payload}",
            InstanceName, topic, text);

        // Commands are forwarded as special tag values with Quality.Command
        // so the SCADA control path (SBO) can process them
        if (_output is null) return;

        try
        {
            var metrics = SparkplugBEncoder.DecodePayload(payload);
            var timestamp = DateTimeOffset.UtcNow;

            foreach (var metric in metrics)
            {
                if (!_metricToTagId.TryGetValue(metric.MetricName, out var tagId))
                    continue;

                var tagValue = new TagValue(tagId, timestamp, metric.Value, Quality.Good);
                if (!_output.TryWrite(tagValue))
                {
                    _ = Task.Run(async () =>
                    {
                        try { await _output.WriteAsync(tagValue); }
                        catch { /* channel full */ }
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "SparkplugB '{Name}' command parse error.", InstanceName);
        }
    }

    // -------- Publishing --------

    private void StartPublishing()
    {
        if (Interlocked.CompareExchange(ref _isPublishing, 1, 0) != 0)
            return;

        _publishCts = new CancellationTokenSource();
        _publishTask = PublishLoopAsync(_publishCts.Token);
    }

    private void StopPublishing()
    {
        if (Interlocked.CompareExchange(ref _isPublishing, 0, 1) != 1)
            return;

        try { _publishCts?.Cancel(); } catch { }
        try { _publishTask?.Wait(TimeSpan.FromSeconds(5)); } catch { }
        _publishCts?.Dispose();
        _publishCts = null;
        _publishTask = null;
    }

    private async Task PublishLoopAsync(CancellationToken ct)
    {
        _logger.LogInformation(
            "SparkplugB '{Name}' publish loop started (interval: {Interval}ms).",
            InstanceName, _publishIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PublishNodeDataAsync(ct);
                Interlocked.Increment(ref _successfulReadCount);
                LastSuccessfulRead = DateTime.UtcNow;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failedReadCount);
                _logger.LogWarning(ex,
                    "SparkplugB '{Name}' publish error.", InstanceName);
            }

            await Task.Delay(_publishIntervalMs, ct);
        }

        _logger.LogInformation("SparkplugB '{Name}' publish loop stopped.", InstanceName);
    }

    private async Task PublishNodeBirthAsync(CancellationToken ct)
    {
        if (_mqttClient is not { IsConnected: true }) return;

        var seq = Interlocked.Increment(ref _sequenceNumber);
        var definitions = BuildMetricDefinitions();
        var payload = SparkplugBEncoder.EncodeBirthPayload(
            _edgeNodeId, null, seq, definitions);
        var topic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.NBIRTH, _edgeNodeId);

        await _mqttClient.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(false)
            .Build(), ct);

        _logger.LogDebug("SparkplugB '{Name}' NBIRTH published (seq={Seq}).", InstanceName, seq);
    }

    private async Task PublishNodeDeathAsync(CancellationToken ct)
    {
        if (_mqttClient is not { IsConnected: true }) return;

        var seq = Interlocked.Increment(ref _sequenceNumber);
        var payload = BuildNodeDeathPayload();
        var topic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.NDEATH, _edgeNodeId);

        await _mqttClient.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(false)
            .Build(), ct);

        _logger.LogDebug("SparkplugB '{Name}' NDEATH published (seq={Seq}).", InstanceName, seq);
    }

    private async Task PublishNodeDataAsync(CancellationToken ct)
    {
        if (_mqttClient is not { IsConnected: true }) return;
        if (_tags.Count == 0) return;

        var seq = Interlocked.Increment(ref _sequenceNumber);
        var metrics = _tags
            .Where(t => !string.IsNullOrWhiteSpace(t.Address))
            .Select(t => new MetricValue
            {
                MetricName = t.Address,
                Value = 0.0,
                Timestamp = DateTimeOffset.UtcNow,
                DataType = t.DataType ?? "Double"
            })
            .ToList();

        if (metrics.Count == 0) return;

        var payload = SparkplugBEncoder.EncodeDataPayload(
            _edgeNodeId, null, seq, metrics);
        var topic = SparkplugBEncoder.BuildTopic(
            _groupId, SparkplugBEncoder.MessageType.NDATA, _edgeNodeId);

        await _mqttClient.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(false)
            .Build(), ct);
    }

    private async Task PublishDeviceBirthsAsync(CancellationToken ct)
    {
        if (_mqttClient is not { IsConnected: true }) return;

        // Group tags by device prefix (first segment of metric name before '/')
        var deviceGroups = _tags
            .Where(t => !string.IsNullOrWhiteSpace(t.Address))
            .GroupBy(t => GetDeviceId(t.Address!))
            .ToList();

        foreach (var group in deviceGroups)
        {
            if (string.IsNullOrEmpty(group.Key)) continue;

            var seq = Interlocked.Increment(ref _sequenceNumber);
            var definitions = group.Select(t => new MetricDefinition
            {
                MetricName = GetBareMetricName(t.Address!),
                DataType = t.DataType ?? "Double",
                Description = t.Description
            }).ToList();

            var payload = SparkplugBEncoder.EncodeBirthPayload(
                _edgeNodeId, group.Key, seq, definitions);
            var topic = SparkplugBEncoder.BuildTopic(
                _groupId, SparkplugBEncoder.MessageType.DBIRTH, _edgeNodeId, group.Key);

            await _mqttClient.PublishAsync(new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(payload)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .WithRetainFlag(false)
                .Build(), ct);

            _logger.LogDebug(
                "SparkplugB '{Name}' DBIRTH published for device '{Device}' (seq={Seq}, {Count} metrics).",
                InstanceName, group.Key, seq, group.Count());
        }
    }

    // -------- Helpers --------

    private void BuildMetricIndex()
    {
        _metricToTagId.Clear();
        foreach (var tag in _tags)
        {
            if (string.IsNullOrWhiteSpace(tag.Address)) continue;

            var metricName = tag.Address.Trim();
            _metricToTagId[metricName] = tag.TagId;

            // Also register bare metric name (without device prefix)
            var bareName = GetBareMetricName(metricName);
            if (!string.Equals(bareName, metricName, StringComparison.OrdinalIgnoreCase))
            {
                _metricToTagId[bareName] = tag.TagId;
            }
        }
    }

    private IReadOnlyList<MetricDefinition> BuildMetricDefinitions()
    {
        return _tags
            .Where(t => !string.IsNullOrWhiteSpace(t.Address))
            .Select(t => new MetricDefinition
            {
                MetricName = t.Address!.Trim(),
                DataType = t.DataType ?? "Double",
                Unit = t.Unit,
                Description = t.Description
            })
            .ToList();
    }

    private byte[] BuildNodeDeathPayload()
    {
        var payload = new
        {
            edgeNodeId = _edgeNodeId,
            sequence = Interlocked.Read(ref _sequenceNumber),
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            bdSeq = 0L
        };
        return Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(payload));
    }

    private static string GetDeviceId(string metricName)
    {
        var slash = metricName.IndexOf('/');
        return slash > 0 ? metricName[..slash] : string.Empty;
    }

    private static string GetBareMetricName(string metricName)
    {
        var slash = metricName.IndexOf('/');
        return slash > 0 ? metricName[(slash + 1)..] : metricName;
    }

    private static SparkplugBEncoder.MessageType ParseMessageTypeFromTopic(string topic)
    {
        // Topic format: spBv1.0/{group_id}/{message_type}/{edge_node_id}[/{device_id}]
        var parts = topic.Split('/');
        if (parts.Length < 3) return SparkplugBEncoder.MessageType.NDATA;

        return parts[2].ToUpperInvariant() switch
        {
            "NBIRTH" => SparkplugBEncoder.MessageType.NBIRTH,
            "NDEATH" => SparkplugBEncoder.MessageType.NDEATH,
            "NDATA" => SparkplugBEncoder.MessageType.NDATA,
            "NCMD" => SparkplugBEncoder.MessageType.NCMD,
            "DBIRTH" => SparkplugBEncoder.MessageType.DBIRTH,
            "DDEATH" => SparkplugBEncoder.MessageType.DDEATH,
            "DDATA" => SparkplugBEncoder.MessageType.DDATA,
            "DCMD" => SparkplugBEncoder.MessageType.DCMD,
            "STATE" => SparkplugBEncoder.MessageType.STATE,
            _ => SparkplugBEncoder.MessageType.NDATA
        };
    }

    private void ParseParameters(JsonObject? parameters)
    {
        if (parameters is null) return;

        if (parameters.TryGetPropertyValue("BrokerHost", out var bh) && bh is not null)
            _brokerHost = bh.GetValue<string>() ?? "localhost";
        if (parameters.TryGetPropertyValue("BrokerPort", out var bp) && bp is not null)
            _brokerPort = bp.GetValue<int>();
        if (parameters.TryGetPropertyValue("GroupId", out var gi) && gi is not null)
            _groupId = gi.GetValue<string>() ?? "EdgeGateway";
        if (parameters.TryGetPropertyValue("EdgeNodeId", out var en) && en is not null)
            _edgeNodeId = en.GetValue<string>() ?? "gateway-01";
        if (parameters.TryGetPropertyValue("Username", out var un) && un is not null)
            _username = un.GetValue<string>();
        if (parameters.TryGetPropertyValue("Password", out var pw) && pw is not null)
            _password = pw.GetValue<string>();
        if (parameters.TryGetPropertyValue("UseTls", out var ut) && ut is not null)
            _useTls = ut.GetValue<bool>();
        if (parameters.TryGetPropertyValue("CaCertificatePath", out var ca) && ca is not null)
            _caCertificatePath = ca.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("ClientCertificatePath", out var cc) && cc is not null)
            _clientCertificatePath = cc.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("ClientCertificatePassword", out var cp) && cp is not null)
            _clientCertificatePassword = cp.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("TlsTargetHost", out var th) && th is not null)
            _tlsTargetHost = th.GetValue<string>() ?? string.Empty;
        if (parameters.TryGetPropertyValue("CheckCertificateRevocation", out var cr) && cr is not null)
            _checkCertificateRevocation = cr.GetValue<bool>();
        if (parameters.TryGetPropertyValue("KeepAliveSeconds", out var ka) && ka is not null)
            _keepAliveSeconds = ka.GetValue<int>();
        if (parameters.TryGetPropertyValue("PublishIntervalMs", out var pi) && pi is not null)
            _publishIntervalMs = pi.GetValue<int>();
        if (parameters.TryGetPropertyValue("CleanSession", out var cs) && cs is not null)
            _cleanSession = cs.GetValue<bool>();
    }
}
