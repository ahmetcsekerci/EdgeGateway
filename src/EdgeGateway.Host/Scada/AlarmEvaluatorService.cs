using System.Collections.Concurrent;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// SCADA alarm değerlendirme motoru.
///
/// Veri hattındaki her etiket değeri, o etikete tanımlı etkin kurallara göre
/// değerlendirilir. Alarm yaşam döngüsü:
///
///   (yok) --tetik--> ActiveUnack --onay--> ActiveAck
///      |                  |                    |
///      |               temizlen             temizlen
///      |                  v                    v
///      +-------------> ClearedUnack        ClearedAck
///                          |
///                        onay
///                          v
///                      ClearedAck
///
/// Ölü bant (deadband), alarmın temizlenmesi için değerin eşiği ters yönde
/// bu kadar aşmasını şart koşar; eşik civarında salınan sinyallerde
/// alarm yağmurunu (chattering) engeller.
///
/// Titreşim önleme (debounce): Tetikleme ve temizlenme için art arda
/// belirli sayıda aynı durumun gözlenmesi gerekir. Bu, gürültülü
/// sinyallerde anlık sıçramaların yanlış alarm oluşturmasını önler.
/// </summary>
public sealed class AlarmEvaluatorService
{
    private readonly IScadaAlarmRepository _repository;
    private readonly IHubContext<EdgeHub> _hub;
    private readonly SmtpNotificationService _notifier;
    private readonly EdgeGateway.Host.Maintenance.WorkOrderService _workOrders;
    private readonly ILogger<AlarmEvaluatorService> _logger;

    /// <summary>
    /// Etkin kuralların bellek içi kopyası (TagId → kurallar).
    /// Her telemetri değerinde veritabanına gitmemek için önbelleklenir.
    /// </summary>
    private volatile Dictionary<string, List<ScadaAlarmRule>> _rulesByTag = new(StringComparer.Ordinal);

    /// <summary>RuleId → açık olay kimliği. Aynı kural için mükerrer olay açılmasını önler.</summary>
    private readonly ConcurrentDictionary<string, long> _openEvents = new(StringComparer.Ordinal);

    /// <summary>
    /// Titreşim önleme (debounce): RuleId → alarm koşulunun art arda kaç kez
    /// sağlandığı. Eşiğe ulaşmadan tetikleme yapılmaz; gürültülü sinyallerde
    /// yanlış alarm yağmurunu engeller.
    /// </summary>
    private readonly ConcurrentDictionary<string, int> _triggerDebounce = new(StringComparer.Ordinal);

    /// <summary>RuleId → temizlenme koşulunun art arda kaç kez sağlandığı.</summary>
    private readonly ConcurrentDictionary<string, int> _clearDebounce = new(StringComparer.Ordinal);

    /// <summary>Tetikleme için gereken art arda değerlendirme sayısı (varsayılan 2).</summary>
    private const int DefaultDebounceThreshold = 2;

    public AlarmEvaluatorService(
        IScadaAlarmRepository repository,
        IHubContext<EdgeHub> hub,
        SmtpNotificationService notifier,
        EdgeGateway.Host.Maintenance.WorkOrderService workOrders,
        ILogger<AlarmEvaluatorService> logger)
    {
        _repository = repository;
        _hub = hub;
        _notifier = notifier;
        _workOrders = workOrders;
        _logger = logger;
    }

    /// <summary>Kural önbelleğini veritabanından yeniler (açılışta ve kural değişiminde).</summary>
    public async Task ReloadRulesAsync(CancellationToken ct = default)
    {
        var rules = await _repository.GetEnabledRulesAsync(ct);

        var byTag = new Dictionary<string, List<ScadaAlarmRule>>(StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            if (!byTag.TryGetValue(rule.TagId, out var list))
            {
                list = new List<ScadaAlarmRule>();
                byTag[rule.TagId] = list;
            }
            list.Add(rule);
        }

        _rulesByTag = byTag;

        // Yeniden başlatmada açık olayları hatırla (aksi halde mükerrer olay açılır).
        _openEvents.Clear();
        _triggerDebounce.Clear();
        _clearDebounce.Clear();
        foreach (var active in await _repository.GetActiveEventsAsync(ct))
        {
            _openEvents[active.RuleId] = active.Id;
        }

        _logger.LogInformation(
            "Alarm kuralları yüklendi: {RuleCount} kural / {TagCount} etiket, {OpenCount} açık alarm.",
            rules.Count, byTag.Count, _openEvents.Count);
    }

    /// <summary>Tek bir telemetri değerini ilgili kurallara göre değerlendirir.</summary>
    public async Task EvaluateAsync(TagValue value, CancellationToken ct = default)
    {
        // Sıcak yol: bu etikete kural yoksa hiçbir iş yapma.
        if (!_rulesByTag.TryGetValue(value.TagId, out var rules) || rules.Count == 0)
        {
            return;
        }

        // Kalitesi kötü veriyle alarm tetiklemek yanıltıcı olur.
        if (value.Quality != Quality.Good)
        {
            return;
        }

        foreach (var rule in rules)
        {
            try
            {
                await EvaluateRuleAsync(rule, value, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Alarm kuralı değerlendirilemedi: {RuleName} ({TagId})", rule.Name, rule.TagId);
            }
        }
    }

    private async Task EvaluateRuleAsync(ScadaAlarmRule rule, TagValue value, CancellationToken ct)
    {
        // Bastırma (suppression) kontrolü: kural bastırılmışsa yeni olay tetiklenmez.
        // Bakım çalışmalarında yanlış alarm yağmurunu engeller.
        if (rule.SuppressUntil.HasValue && rule.SuppressUntil.Value > DateTimeOffset.UtcNow)
        {
            return;
        }

        var inAlarm = IsInAlarm(rule, value.Value);
        var hasOpen = _openEvents.TryGetValue(rule.Id, out var openId);

        if (inAlarm && !hasOpen)
        {
            // Raf kontrolü: mevcut olay rafa kaldırılmışsa yeni tetikleme yapılmaz.
            if (await IsShelvedAsync(rule.Id, ct))
            {
                return;
            }

            // Titreşim önleme: alarm koşulu art arda DebounceThreshold kez
            // sağlanmadan tetikleme yapılmaz (sahte sinyal sıçramalarını filtreler).
            var count = _triggerDebounce.AddOrUpdate(rule.Id, 1, (_, prev) => prev + 1);

            // Karşıt sayacı sıfırla (temizlenme eğilimi kırıldı).
            _clearDebounce.TryRemove(rule.Id, out _);

            if (count >= DefaultDebounceThreshold)
            {
                _triggerDebounce.TryRemove(rule.Id, out _);
                await RaiseAsync(rule, value, ct);
            }
            return;
        }

        if (inAlarm && hasOpen)
        {
            // Alarm hâlâ aktif; titreşim sayaçlarına dokunmaya gerek yok.
            return;
        }

        if (!inAlarm && hasOpen && ShouldClear(rule, value.Value))
        {
            // Titreşim önleme: temizlenme koşulu da art arda DebounceThreshold kez
            // sağlanmadan kapatılmaz (gürültüde hemen kapanıp tekrar açılmasını önler).
            var count = _clearDebounce.AddOrUpdate(rule.Id, 1, (_, prev) => prev + 1);

            // Karşıt sayacı sıfırla.
            _triggerDebounce.TryRemove(rule.Id, out _);

            if (count >= DefaultDebounceThreshold)
            {
                _clearDebounce.TryRemove(rule.Id, out _);
                await ClearAsync(rule, openId, ct);
            }
            return;
        }

        if (!inAlarm)
        {
            // Değer normal sınırlarda, alarm yok → tetikleme sayacını sıfırla.
            _triggerDebounce.TryRemove(rule.Id, out _);
        }

        if (!ShouldClear(rule, value.Value))
        {
            // Değer hâlâ temizlenme eşiğini aşmamış → temizlenme sayacını sıfırla.
            _clearDebounce.TryRemove(rule.Id, out _);
        }
    }

    /// <summary>Değer alarm koşulunu sağlıyor mu?</summary>
    private static bool IsInAlarm(ScadaAlarmRule rule, double value) => rule.AlarmType switch
    {
        AlarmTypes.HighHigh or AlarmTypes.High => value > rule.ThresholdValue,
        AlarmTypes.Low or AlarmTypes.LowLow => value < rule.ThresholdValue,
        // Dijital eşleşme: kayan nokta toleransıyla karşılaştır.
        AlarmTypes.DigitalMatch => Math.Abs(value - rule.ThresholdValue) < 0.5,
        _ => false
    };

    /// <summary>
    /// Ölü bant uygulanmış temizlenme koşulu. Değerin eşiği ters yönde
    /// <see cref="ScadaAlarmRule.Deadband"/> kadar aşması gerekir.
    /// </summary>
    private static bool ShouldClear(ScadaAlarmRule rule, double value)
    {
        var db = Math.Abs(rule.Deadband);

        return rule.AlarmType switch
        {
            AlarmTypes.HighHigh or AlarmTypes.High => value <= rule.ThresholdValue - db,
            AlarmTypes.Low or AlarmTypes.LowLow => value >= rule.ThresholdValue + db,
            AlarmTypes.DigitalMatch => Math.Abs(value - rule.ThresholdValue) >= 0.5,
            _ => true
        };
    }

    private async Task RaiseAsync(ScadaAlarmRule rule, TagValue value, CancellationToken ct)
    {
        var evt = new ScadaAlarmEvent
        {
            RuleId = rule.Id,
            TagId = rule.TagId,
            RuleName = string.IsNullOrWhiteSpace(rule.Name) ? $"{rule.TagId} {rule.AlarmType}" : rule.Name,
            Severity = rule.Severity,
            AlarmType = rule.AlarmType,
            State = AlarmStates.ActiveUnack,
            ValueAtTrigger = value.Value,
            ThresholdValue = rule.ThresholdValue,
            TriggeredAt = DateTimeOffset.UtcNow,
        };

        var id = await _repository.InsertEventAsync(evt, ct);
        evt.Id = id;
        _openEvents[rule.Id] = id;

        _logger.LogWarning(
            "ALARM: {RuleName} — {TagId} = {Value} ({AlarmType} eşik {Threshold}, {Severity})",
            evt.RuleName, evt.TagId, evt.ValueAtTrigger, evt.AlarmType, evt.ThresholdValue, evt.Severity);

        // Otomatik bakım iş emri tetiği (Phase 5). Hata veri hattını bozmamalı.
        if (rule.AutoCreateWorkOrder)
        {
            try
            {
                await _workOrders.CreateFromAlarmAsync(evt, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Alarm '{Rule}' için otomatik iş emri oluşturulamadı.", evt.RuleName);
            }
        }

        await BroadcastAsync(evt, ct);

        if (rule.NotifyEmail)
        {
            // E-posta gönderimi veri hattını bloklamamalı.
            _ = _notifier.SendAlarmEmailAsync(evt);
        }
    }

    private async Task ClearAsync(ScadaAlarmRule rule, long eventId, CancellationToken ct)
    {
        var evt = await _repository.GetEventByIdAsync(eventId, ct);
        _openEvents.TryRemove(rule.Id, out _);

        if (evt is null)
        {
            return;
        }

        // Onaylanmışsa doğrudan kapanır; onaylanmamışsa operatör onayı beklenir.
        evt.State = evt.State == AlarmStates.ActiveAck
            ? AlarmStates.ClearedAck
            : AlarmStates.ClearedUnack;
        evt.ClearedAt = DateTimeOffset.UtcNow;

        await _repository.UpdateEventStateAsync(evt, ct);

        _logger.LogInformation(
            "Alarm temizlendi: {RuleName} — {TagId} (durum {State})",
            evt.RuleName, evt.TagId, evt.State);

        await BroadcastAsync(evt, ct);
    }

    /// <summary>
    /// Kural ID'sine ait açık olayın rafa kaldırılıp kaldırılmadığını kontrol eder.
    /// Raf süresi dolmuşsa kendiliğinden temizlenmiş olabilir.
    /// </summary>
    private async Task<bool> IsShelvedAsync(string ruleId, CancellationToken ct)
    {
        if (_openEvents.TryGetValue(ruleId, out var openId))
        {
            var existing = await _repository.GetEventByIdAsync(openId, ct);
            if (existing is { ShelvedUntil: not null } && existing.ShelvedUntil.Value > DateTimeOffset.UtcNow)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Alarm olayını tüm SignalR istemcilerine yayınlar.</summary>
    public async Task BroadcastAsync(ScadaAlarmEvent evt, CancellationToken ct = default)
    {
        try
        {
            await _hub.Clients.All.SendAsync("AlarmEvent", evt, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Alarm olayı yayınlanamadı (SignalR).");
        }
    }
}

/// <summary>
/// Açılışta alarm kurallarını yükleyen barındırılan servis.
/// Veritabanı göçü tamamlandıktan sonra çalışır.
/// </summary>
public sealed class AlarmEvaluatorBootstrap : BackgroundService
{
    private readonly AlarmEvaluatorService _evaluator;
    private readonly ILogger<AlarmEvaluatorBootstrap> _logger;

    public AlarmEvaluatorBootstrap(
        AlarmEvaluatorService evaluator,
        ILogger<AlarmEvaluatorBootstrap> logger)
    {
        _evaluator = evaluator;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _evaluator.ReloadRulesAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Alarm kuralları açılışta yüklenemedi.");
        }
    }
}