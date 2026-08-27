using Opc.Ua;
using Opc.Ua.Client;
using EdgeGateway.Core.Models;

namespace EdgeGateway.Host.Adapters;

/// <summary>
/// OPC UA Historical Access (HA) service.
/// Reads historical data from OPC UA servers supporting the HistoryRead service
/// (Part 11 of the OPC UA specification). Supports raw and processed (min/max/avg)
/// value reads with configurable time ranges and limits.
/// </summary>
public sealed class OpcUaHistoricalAccessService
{
    private readonly ILogger<OpcUaHistoricalAccessService> _logger;

    public OpcUaHistoricalAccessService(ILogger<OpcUaHistoricalAccessService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Reads raw historical values for a single NodeId from an active OPC UA session.
    /// </summary>
    public async Task<OpcHaSeries> ReadRawHistoryAsync(
        Session session,
        string tagId,
        NodeId nodeId,
        DateTime startTime,
        DateTime endTime,
        int maxCount = 1000,
        bool returnBounds = false,
        CancellationToken ct = default)
    {
        if (session is null) throw new ArgumentNullException(nameof(session));

        var series = new OpcHaSeries
        {
            TagId = tagId,
            NodeId = nodeId.ToString(),
            Success = false,
            StatusCode = "NotExecuted",
        };

        try
        {
            var details = new ReadRawModifiedDetails
            {
                StartTime = startTime,
                EndTime = endTime,
                NumValuesPerNode = (uint)Math.Max(1, maxCount),
                IsReadModified = false,
                ReturnBounds = returnBounds,
            };

            var nodesToRead = new HistoryReadValueIdCollection
            {
                new HistoryReadValueId
                {
                    NodeId = nodeId,
                    IndexRange = null,
                    DataEncoding = null,
                    ContinuationPoint = null,
                }
            };

            var response = await session.HistoryReadAsync(
                requestHeader: null,
                historyReadDetails: new ExtensionObject(details),
                TimestampsToReturn.Both,
                releaseContinuationPoints: false,
                nodesToRead: nodesToRead,
                ct).ConfigureAwait(false);
            var responseHeader = response.ResponseHeader;
            var results = response.Results;

            if (!StatusCode.IsGood(responseHeader.ServiceResult))
            {
                _logger.LogWarning(
                    "OPC UA HistoryRead failed for {NodeId}: {Status}",
                    nodeId, responseHeader.ServiceResult);
                series.StatusCode = responseHeader.ServiceResult.ToString();
                return series;
            }

            if (results is { Count: > 0 })
            {
                var result = results[0];
                series.Success = StatusCode.IsGood(result.StatusCode);
                series.StatusCode = result.StatusCode.ToString();

                if (StatusCode.IsGood(result.StatusCode) &&
                    result.HistoryData?.Body is HistoryData historyData &&
                    historyData.DataValues.Count > 0)
                {
                    var values = new List<OpcHaDataPoint>(historyData.DataValues.Count);
                    foreach (var dv in historyData.DataValues)
                    {
                        values.Add(new OpcHaDataPoint
                        {
                            Timestamp = dv.SourceTimestamp != DateTime.MinValue
                                ? new DateTimeOffset(dv.SourceTimestamp.ToUniversalTime(), TimeSpan.Zero)
                                : DateTimeOffset.UtcNow,
                            Value = ConvertOpcValue(dv.WrappedValue),
                            Quality = StatusCode.IsGood(dv.StatusCode) ? Quality.Good : Quality.Bad,
                            StatusCode = dv.StatusCode.ToString(),
                        });
                    }

                    series.DataPoints = values;
                    _logger.LogInformation(
                        "OPC UA HA: {NodeId} returned {Count} raw values ({StartTime} → {EndTime}).",
                        nodeId, values.Count, startTime, endTime);
                }
            }
            else
            {
                _logger.LogWarning("OPC UA HA: {NodeId} HistoryRead returned empty results.", nodeId);
                series.StatusCode = "EmptyResults";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC UA HA: {NodeId} HistoryRead failed.", nodeId);
            series.StatusCode = ex.Message;
        }

        return series;
    }

    /// <summary>
    /// Reads processed (aggregated) historical values for a single NodeId.
    /// Uses OPC UA aggregate functions per Part 11 §5.4.3.
    /// </summary>
    public async Task<OpcHaSeries> ReadProcessedHistoryAsync(
        Session session,
        string tagId,
        NodeId nodeId,
        string aggregateType,
        DateTime startTime,
        DateTime endTime,
        double processingIntervalMs = 60000,
        CancellationToken ct = default)
    {
        if (session is null) throw new ArgumentNullException(nameof(session));

        var series = new OpcHaSeries
        {
            TagId = tagId,
            NodeId = nodeId.ToString(),
            AggregateType = aggregateType,
            Success = false,
            StatusCode = "NotExecuted",
        };

        try
        {
            var aggregateNodeId = MapAggregateNodeId(aggregateType);

            var details = new ReadProcessedDetails
            {
                StartTime = startTime,
                EndTime = endTime,
                ProcessingInterval = processingIntervalMs,
                AggregateType = new NodeIdCollection { aggregateNodeId },
            };

            var nodesToRead = new HistoryReadValueIdCollection
            {
                new HistoryReadValueId
                {
                    NodeId = nodeId,
                    IndexRange = null,
                    DataEncoding = null,
                    ContinuationPoint = null,
                }
            };

            var response = await session.HistoryReadAsync(
                requestHeader: null,
                historyReadDetails: new ExtensionObject(details),
                TimestampsToReturn.Both,
                releaseContinuationPoints: false,
                nodesToRead: nodesToRead,
                ct).ConfigureAwait(false);
            var responseHeader = response.ResponseHeader;
            var results = response.Results;

            if (!StatusCode.IsGood(responseHeader.ServiceResult))
            {
                _logger.LogWarning(
                    "OPC UA HA ({Aggregate}): {NodeId} HistoryRead failed — {Status}",
                    aggregateType, nodeId, responseHeader.ServiceResult);
                series.StatusCode = responseHeader.ServiceResult.ToString();
                return series;
            }

            if (results is { Count: > 0 })
            {
                var result = results[0];
                series.Success = StatusCode.IsGood(result.StatusCode);
                series.StatusCode = result.StatusCode.ToString();

                if (StatusCode.IsGood(result.StatusCode) &&
                    result.HistoryData?.Body is HistoryData historyData &&
                    historyData.DataValues.Count > 0)
                {
                    var values = new List<OpcHaDataPoint>(historyData.DataValues.Count);
                    foreach (var dv in historyData.DataValues)
                    {
                        values.Add(new OpcHaDataPoint
                        {
                            Timestamp = dv.SourceTimestamp != DateTime.MinValue
                                ? new DateTimeOffset(dv.SourceTimestamp.ToUniversalTime(), TimeSpan.Zero)
                                : DateTimeOffset.UtcNow,
                            Value = ConvertOpcValue(dv.WrappedValue),
                            Quality = StatusCode.IsGood(dv.StatusCode) ? Quality.Good : Quality.Bad,
                            StatusCode = dv.StatusCode.ToString(),
                        });
                    }

                    series.DataPoints = values;
                    _logger.LogInformation(
                        "OPC UA HA ({Aggregate}): {NodeId} returned {Count} processed values (interval={Interval}ms).",
                        aggregateType, nodeId, values.Count, processingIntervalMs);
                }
            }
            else
            {
                _logger.LogWarning(
                    "OPC UA HA ({Aggregate}): {NodeId} returned null/empty response.",
                    aggregateType, nodeId);
                series.StatusCode = "EmptyResults";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "OPC UA HA ({Aggregate}): {NodeId} processed read failed.",
                aggregateType, nodeId);
            series.StatusCode = ex.Message;
        }

        return series;
    }

    /// <summary>
    /// Reads raw historical data in batches by issuing individual HistoryRead
    /// calls per node. Returns results in the same order as the requests.
    /// </summary>
    public async Task<IReadOnlyList<OpcHaSeries>> ReadRawHistoryBatchAsync(
        Session session,
        IReadOnlyList<OpcHaReadRequest> requests,
        CancellationToken ct = default)
    {
        if (session is null) throw new ArgumentNullException(nameof(session));
        if (requests is null || requests.Count == 0) return Array.Empty<OpcHaSeries>();

        var results = new List<OpcHaSeries>(requests.Count);

        foreach (var req in requests)
        {
            ct.ThrowIfCancellationRequested();

            var series = await ReadRawHistoryAsync(
                session,
                req.TagId,
                req.NodeId,
                req.StartTime,
                req.EndTime,
                req.MaxCount,
                req.ReturnBounds,
                ct).ConfigureAwait(false);

            results.Add(series);
        }

        return results;
    }

    /// <summary>
    /// Checks whether the server supports Historical Access by browsing the
    /// ServerCapabilities node for HistoryServerCapabilities.
    /// </summary>
    public async Task<OpcHaCapabilities?> GetHistoricalCapabilitiesAsync(
        Session session,
        CancellationToken cancellationToken = default)
    {
        if (session is null) return null;

        try
        {
            var capabilitiesNode = new NodeId(Objects.Server_ServerCapabilities);

            var browser = new Browser(session)
            {
                BrowseDirection = BrowseDirection.Forward,
                ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                IncludeSubtypes = true,
                NodeClassMask = (int)NodeClass.Object,
            };

            var refs = await browser.BrowseAsync(capabilitiesNode, cancellationToken).ConfigureAwait(false);
            var haCapNode = refs?.FirstOrDefault(r =>
                r.DisplayName?.Text == "HistoryServerCapabilities");

            if (haCapNode is null)
            {
                _logger.LogInformation("OPC UA server does not advertise HistoryServerCapabilities.");
                return null;
            }

            var haCapNodeId = (NodeId)haCapNode.NodeId;

            var readIds = new ReadValueIdCollection
            {
                new ReadValueId
                {
                    NodeId = new NodeId(haCapNodeId.Identifier + ".AccessHistoryDataCapability",
                        haCapNodeId.NamespaceIndex),
                    AttributeId = Attributes.Value,
                },
                new ReadValueId
                {
                    NodeId = new NodeId(haCapNodeId.Identifier + ".AccessHistoryEventsCapability",
                        haCapNodeId.NamespaceIndex),
                    AttributeId = Attributes.Value,
                },
                new ReadValueId
                {
                    NodeId = new NodeId(haCapNodeId.Identifier + ".MaxReturnDataValues",
                        haCapNodeId.NamespaceIndex),
                    AttributeId = Attributes.Value,
                },
            };

            var response = await session.ReadAsync(
                requestHeader: null,
                maxAge: 0,
                TimestampsToReturn.Neither,
                readIds,
                cancellationToken).ConfigureAwait(false);
            var responseHeader = response.ResponseHeader;
            var results = response.Results;

            var accessHistoryData = false;
            var accessHistoryEvents = false;
            uint maxReturnDataValues = 0;

            if (StatusCode.IsGood(responseHeader.ServiceResult) && results.Count >= 3)
            {
                accessHistoryData = results[0]?.Value is true;
                accessHistoryEvents = results[1]?.Value is true;

                if (results[2]?.Value is uint u) maxReturnDataValues = u;
                else if (results[2]?.Value is int i && i >= 0) maxReturnDataValues = (uint)i;
                else if (results[2]?.Value is ushort us) maxReturnDataValues = us;
            }

            return new OpcHaCapabilities
            {
                AccessHistoryData = accessHistoryData,
                AccessHistoryEvents = accessHistoryEvents,
                MaxReturnDataValues = maxReturnDataValues,
                IsSupported = accessHistoryData,
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OPC UA HA capability detection failed.");
            return null;
        }
    }

    // -------- Private helpers --------

    private static NodeId MapAggregateNodeId(string aggregateType) => aggregateType.ToLowerInvariant() switch
    {
        "min" or "minimum" => new NodeId(ObjectIds.AggregateFunction_Minimum),
        "max" or "maximum" => new NodeId(ObjectIds.AggregateFunction_Maximum),
        "avg" or "average" => new NodeId(ObjectIds.AggregateFunction_Average),
        "count" => new NodeId(ObjectIds.AggregateFunction_Count),
        "range" => new NodeId(ObjectIds.AggregateFunction_Range),
        "durationgood" or "duration_good" => new NodeId(ObjectIds.AggregateFunction_DurationGood),
        "durationbad" or "duration_bad" => new NodeId(ObjectIds.AggregateFunction_DurationBad),
        "start" => new NodeId(ObjectIds.AggregateFunction_Start),
        "end" => new NodeId(ObjectIds.AggregateFunction_End),
        _ => new NodeId(ObjectIds.AggregateFunction_Average),
    };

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
            sbyte sb => sb,
            bool bo => bo ? 1.0 : 0.0,
            ushort us => us,
            uint ui => ui,
            ulong ul => (double)ul,
            string s => double.TryParse(s,
                System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture,
                out var dp) ? dp : 0.0,
            null => 0.0,
            _ => 0.0,
        };
    }
}

// =========================================================================
// DTO / Result types for OPC UA Historical Access
// =========================================================================

/// <summary>A single request to read raw historical data from an OPC UA node.</summary>
public sealed class OpcHaReadRequest
{
    public string TagId { get; set; } = string.Empty;
    public NodeId NodeId { get; set; } = NodeId.Null;
    public DateTime StartTime { get; set; } = DateTime.UtcNow.AddHours(-1);
    public DateTime EndTime { get; set; } = DateTime.UtcNow;
    public int MaxCount { get; set; } = 1000;
    public bool ReturnBounds { get; set; } = false;
}

/// <summary>A single historical data point returned by the server.</summary>
public sealed class OpcHaDataPoint
{
    public DateTimeOffset Timestamp { get; set; }
    public double Value { get; set; }
    public Quality Quality { get; set; } = Quality.Good;
    public string StatusCode { get; set; } = string.Empty;
}

/// <summary>A complete historical data series for one tag.</summary>
public sealed class OpcHaSeries
{
    public string TagId { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public string? AggregateType { get; set; }
    public bool Success { get; set; }
    public string StatusCode { get; set; } = string.Empty;
    public List<OpcHaDataPoint> DataPoints { get; set; } = new();
}

/// <summary>OPC UA Historical Access server capabilities.</summary>
public sealed class OpcHaCapabilities
{
    public bool AccessHistoryData { get; set; }
    public bool AccessHistoryEvents { get; set; }
    public uint MaxReturnDataValues { get; set; }
    public bool IsSupported { get; set; }
}
