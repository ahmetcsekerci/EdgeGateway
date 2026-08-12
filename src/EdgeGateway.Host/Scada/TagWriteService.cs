using EdgeGateway.Core.Abstractions;
using EdgeGateway.Host.Adapters;
using EdgeGateway.Host.Api;
using EdgeGateway.Host.HighAvailability;
using EdgeGateway.Infrastructure.Sqlite;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace EdgeGateway.Host.Scada;

public sealed class TagWriteResult
{
    public bool Success { get; set; }
    public string TagId { get; set; } = string.Empty;
    public double? OldValue { get; set; }
    public double NewValue { get; set; }
    public string? Error { get; set; }
    public long AuditLogId { get; set; }
}

/// <summary>
/// Supervisory-control application service. It orchestrates domain validation, access
/// policy, durable intent/result auditing, protocol execution and realtime notification.
/// Persistence and authorization details are owned by dedicated module services.
/// </summary>
public sealed class TagWriteService
{
    private readonly ITagRepository _tags;
    private readonly ProtocolAdapterRegistry _registry;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly ILogger<TagWriteService> _logger;
    private readonly IControlAuditStore _audit;
    private readonly IControlAccessPolicyService _access;
    private readonly IGatewayLeadership? _leadership;
    private readonly HaOptions? _haOptions;

    public TagWriteService(ITagRepository tags, ProtocolAdapterRegistry registry,
        ISqliteConnectionFactory db, IHubContext<EdgeHub> hub, ILogger<TagWriteService> logger,
        IUserRepository? users = null, IControlAuditStore? auditStore = null,
        IControlAccessPolicyService? accessPolicy = null,
        IGatewayLeadership? leadership = null, IOptions<HaOptions>? haOptions = null)
    {
        _tags = tags;
        _registry = registry;
        _hub = hub;
        _logger = logger;
        _audit = auditStore ?? new SqliteControlAuditStore(db, logger);
        _access = accessPolicy ?? new SqliteControlAccessPolicyService(db, users);
        _leadership = leadership;
        _haOptions = haOptions?.Value;
    }

    public Task<TagWriteResult> WriteAsync(long tagRowId, double value, string? userId, CancellationToken ct = default)
        => WriteAsync(tagRowId, value, userId, reason: null, ct);

    public async Task<TagWriteResult> WriteAsync(long tagRowId, double value, string? userId, string? reason, CancellationToken ct = default)
    {
        var user = string.IsNullOrWhiteSpace(userId) ? "unknown" : userId.Trim();
        var tag = await _tags.GetByIdAsync(tagRowId, ct);
        if (tag is null) return new TagWriteResult { Success = false, Error = "Etiket bulunamadı." };

        if (tag.IsCalculated)
            return await RejectAsync(tag.TagId, tag.Address, value, user, reason, "Hesaplanan etikete yazılamaz.", ct);
        if (!tag.Writable)
            return await RejectAsync(tag.TagId, tag.Address, value, user, reason, "Etiket salt okunur; kontrol komutu reddedildi.", ct);
        if (string.IsNullOrWhiteSpace(tag.AdapterInstance))
            return await RejectAsync(tag.TagId, tag.Address, value, user, reason, "Kontrol etiketi açık bir AdapterInstance belirtmelidir.", ct);

        var entry = _registry.Get(tag.AdapterInstance);
        if (entry is null)
            return await RejectAsync(tag.TagId, tag.Address, value, user, reason, $"Yapılandırılmış adaptör bulunamadı: '{tag.AdapterInstance}'.", ct);

        var accessError = await _access.ValidateWriteAsync(tag.TagId, user, ct);
        if (accessError is not null)
            return await RejectAsync(tag.TagId, tag.Address, value, user, reason, accessError, ct);

        // HTTP middleware is the first fence, but a long-running request can lose
        // its lease after entering the handler. Revalidate immediately before the
        // durable command intent and again immediately before touching the PLC.
        var fence = await ValidateControlFenceAsync(ct);
        if (!fence.IsValid)
        {
            return new TagWriteResult
            {
                Success = false,
                TagId = tag.TagId,
                NewValue = value,
                Error = $"HA control fence rejected the write ({fence.Reason}).",
            };
        }

        var intentId = await _audit.AppendAsync(tag.TagId, tag.Address, null, value, user, "CommandIntent", null, reason, ct);

        fence = await ValidateControlFenceAsync(ct);
        if (!fence.IsValid)
        {
            var fencedId = await _audit.AppendAsync(
                tag.TagId,
                tag.Address,
                null,
                value,
                user,
                "CommandFenced",
                $"HA fence changed before protocol execution ({fence.Reason}).",
                reason,
                ct);
            return new TagWriteResult
            {
                Success = false,
                TagId = tag.TagId,
                NewValue = value,
                Error = $"HA control fence changed before protocol execution ({fence.Reason}).",
                AuditLogId = fencedId,
            };
        }

        bool success;
        double? oldValue;
        string? error;
        switch (entry.Adapter)
        {
            case OpcUaAdapter opcUa:
                var opc = await opcUa.WriteNodeAsync(tag.Address, value, ct);
                success = opc.Success; oldValue = opc.OldValue; error = opc.Error; break;
            case ModbusTcpAdapter modbus:
                var mb = await modbus.WriteRegisterAsync(tag.Address, value, ct);
                success = mb.Success; oldValue = mb.OldValue; error = mb.Error; break;
            default:
                success = false; oldValue = null; error = $"Yazma bu adaptörde desteklenmiyor: {entry.Adapter.AdapterType}."; break;
        }

        long resultId;
        try
        {
            resultId = await _audit.AppendAsync(tag.TagId, tag.Address, oldValue, value, user,
                success ? "CommandSucceeded" : "CommandFailed", error, reason, ct);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "CONTROL STATE INDETERMINATE after intent #{IntentId}: {TagId}={Value}", intentId, tag.TagId, value);
            throw new InvalidOperationException($"Control command outcome is indeterminate because result audit persistence failed (intent #{intentId}).", ex);
        }

        if (!success)
            return new TagWriteResult { Success = false, TagId = tag.TagId, OldValue = oldValue, NewValue = value, Error = error, AuditLogId = resultId };

        try
        {
            await _hub.Clients.All.SendAsync("TagWriteCompleted", new TagWriteNotification
            {
                TagId = tag.TagId, NewValue = value, OldValue = oldValue, UserId = user, Timestamp = DateTimeOffset.UtcNow,
            }, ct);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Yazma bildirimi yayınlanamadı."); }

        return new TagWriteResult { Success = true, TagId = tag.TagId, OldValue = oldValue, NewValue = value, AuditLogId = resultId };
    }

    private async Task<HaLeaseFenceDecision> ValidateControlFenceAsync(CancellationToken ct)
    {
        if (_leadership is null || _haOptions is null || !_leadership.IsEnabled || !_haOptions.Enabled)
        {
            return HaLeaseFenceDecision.Valid(_leadership?.Epoch ?? 0, _leadership?.InstanceId);
        }

        return await HaLeaseFence.ValidateAsync(_leadership, _haOptions, ct);
    }

    private async Task<TagWriteResult> RejectAsync(string tagId, string nodeId, double value, string user,
        string? reason, string message, CancellationToken ct)
    {
        var id = await _audit.AppendAsync(tagId, nodeId, null, value, user, "Rejected", message, reason, ct);
        return new TagWriteResult { Success = false, TagId = tagId, NewValue = value, Error = message, AuditLogId = id };
    }

    public Task<List<TagWriteLog>> GetAuditLogAsync(string? tagId = null, int limit = 200, CancellationToken ct = default)
        => _audit.ReadAsync(tagId, limit, ct);

    public Task<ControlAuditVerification> VerifyAuditChainAsync(CancellationToken ct = default)
        => _audit.VerifyAsync(ct);
}

public sealed class TagWriteNotification
{
    public string TagId { get; set; } = string.Empty;
    public double NewValue { get; set; }
    public double? OldValue { get; set; }
    public string UserId { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
}
