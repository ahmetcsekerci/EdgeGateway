using System.Collections.Concurrent;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.SignalR;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// SCADA alarm değerlendirme motoru — ISA-18.2 uyumlu yaşam döngüsü.
///
/// Veri hattındaki her etiket değeri, o etikete tanımlı etkin kurallara göre
/// değerlendirilir. ISA-18.2 alarm durum makinesi:
///
///                    ┌── tetik ──► ActiveUnack ── onay ──► ActiveAck
///                    │                 │                       │
///                    │              temizlen                temizlen
///                    │                 v                       v
///   ClearedAck ◄── onay ◄── ClearedUnack                 ClearedAck
///       │                        │
///       │                     tetik (titreşim)
///       │                        v
///       └────── güncelle ──► ActiveUnack (occurrence_count++,
///                            yeni e-posta/iş emri YOK)
///
/// Kritik ISA-18.2 kuralları:
/// 1. E-posta ve otomatik iş emri YALNIZCA ilk tetikleme kenarında
///    (Normal / ClearedAck → ActiveUnack) üretilir.
/// 2. Titreşim (chattering): Alarm koşulu tekrar sağlandığında mevcut
///    olayın occurrence_count artırılır, yeni olay/iş emri/e-posta
///    oluşturulmaz.
/// 3. Yeniden silahlanma (re-arm): Kural ancak ClearedAck durumuna
///    ulaştığında (operatör onayı + temizlenme) yeni bir döngü için
///    hazır hale gelir.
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

    /// <summary>
    /// RuleId → mevcut olay kimliği. ISA-18.2: hem aktif (ActiveUnack/ActiveAck)
    /// hem de onaylanmamış temizlenmiş (ClearedUnack) olayları içerir.
    /// Yalnızca ClearedAck durumunda kaldırılır — böylece yeniden tetikleme
    /// yeni olay değil occurrence güncellemesi üretir.
    /// </summary>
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

        // Yeniden başlatmada TÜM onaylanmamış olayları hatırla:
        // Aktif olaylar (ActiveUnack/ActiveAck) + onaylanmamış temizlenmiş (ClearedUnack).
        // ClearedUnack olaylarını da yüklemezsek, yeniden tetiklemede mükerrer
        // olay/iş emri/e-posta oluşur (ISA-18.2 ihlali).
        _openEvents.Clear();
        _triggerDebounce.Clear();
        _clearDebounce.Clear();

        var allUnacked = await _repository.GetAllUnacknowledgedEventsAsync(ct);
        foreach (var evt in allUnacked)
        {
            // Aynı kurala ait birden fazla onaylanmamış olay varsa en yenisini tut.
            // (Normal şartlarda tek olması beklenir; veri bütünlüğü için koruma.)
            if (!_openEvents.ContainsKey(evt.RuleId))
            {
                _openEvents[evt.RuleId] = evt.Id;
            }
        }

        var activeCount = allUnacked.Count(e => AlarmStates.IsActive(e.State));
        var clearedCount = allUnacked.Count(e => !AlarmStates.IsActive(e.State));

        _logger.LogInformation(
            "Alarm kuralları yüklendi: {RuleCount} kural / {TagCount} etiket, " +
            "{OpenCount} onaylanmamış olay ({ActiveCount} aktif, {ClearedCount} temizlenmiş-onaysız).",
            rules.Count, byTag.Count, _openEvents.Count, activeCount, clearedCount);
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
            // ISA-18.2: Mevcut onaylanmamış olay var — yeni olay oluşturma.
            // Bunun yerine occurrence_count artır ve durumu ActiveUnack olarak güncelle
            // (ClearedUnack → ActiveUnack re-aktivasyonu).
            // E-posta ve iş emri YENIDEN gönderilmez (titreşim bastırma).
            await ReActivateOrBumpAsync(rule, openId, value, ct);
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
                await ClearAsync(rule, openId, value, ct);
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

    /// <summary>
    /// İlk tetikleme kenarı: Normal / ClearedAck → ActiveUnack.
    /// ISA-18.2: YANLIZCA bu geçişte e-posta ve otomatik iş emri üretilir.
    /// </summary>
    private async Task RaiseAsync(ScadaAlarmRule rule, TagValue value, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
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
            TriggeredAt = now,
            LastOccurrenceTime = now,
            OccurrenceCount = 1,
        };

        var id = await _repository.InsertEventAsync(evt, ct);
        evt.Id = id;
        _openEvents[rule.Id] = id;

        _logger.LogWarning(
            "ALARM: {RuleName} — {TagId} = {Value} ({AlarmType} eşik {Threshold}, {Severity})",
            evt.RuleName, evt.TagId, evt.ValueAtTrigger, evt.AlarmType, evt.ThresholdValue, evt.Severity);

        // Birleşik "aktif bilet" kontrolü (çift bastırma): Yeni bir iş emri VEYA bildirim
        // e-postası tetiklemeden ÖNCE, bu alarm kuralına bağlı çözülmemiş
        // (status NOT IN 'Resolved','Closed') bir iş emri olup olmadığına bakılır.
        // Böyle bir bilet varsa teknisyen zaten üzerinde çalışıyordur; ikisi de bastırılır.
        if (rule.AutoCreateWorkOrder || rule.NotifyEmail)
        {
            var activeTicket = await _workOrders.FindActiveTicketByRuleAsync(rule.Id, ct);

            if (activeTicket is not null)
            {
                _logger.LogInformation(
                    "Suppressed email and work order auto-creation: Active unresolved ticket " +
                    "#{TicketId} already exists for AlarmRuleId {RuleId}.",
                    activeTicket.Id, rule.Id);
            }
            else
            {
                // Otomatik bakım iş emri tetiği (yalnızca ilk tetikleme kenarında, açık bilet yokken).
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

                // E-posta bildirimi (yalnızca ilk tetikleme kenarında, açık bilet yokken).
                if (rule.NotifyEmail)
                {
                    _ = _notifier.SendAlarmEmailAsync(evt);
                }
            }
        }

        await BroadcastAsync(evt, ct);
    }

    /// <summary>
    /// ISA-18.2 titreşim bastırma: Mevcut onaylanmamış olayı yeniden etkinleştir
    /// veya occurrence sayacını artır. Yeni olay, e-posta veya iş emri OLUŞTURULMAZ.
    ///
    /// Durum akışı:
    ///   - ClearedUnack → ActiveUnack (yeniden aktif, occurrence_count++)
    ///   - ActiveUnack / ActiveAck → occurrence_count++ (zaten aktif)
    /// </summary>
    private async Task ReActivateOrBumpAsync(
        ScadaAlarmRule rule, long eventId, TagValue value, CancellationToken ct)
    {
        var existing = await _repository.GetEventByIdAsync(eventId, ct);
        if (existing is null)
        {
            // Veri bütünlüğü: önbellekteki olay DB'de yok → temizle ve yeni oluştur.
            _openEvents.TryRemove(rule.Id, out _);
            await RaiseAsync(rule, value, ct);
            return;
        }

        var wasCleared = !AlarmStates.IsActive(existing.State);

        if (wasCleared)
        {
            // ClearedUnack → ActiveUnack: yeniden aktif et.
            existing.State = AlarmStates.ActiveUnack;
            existing.ClearedAt = null;
            existing.LastOccurrenceTime = DateTimeOffset.UtcNow;
            existing.OccurrenceCount++;

            await _repository.UpdateEventStateAsync(existing, ct);

            _logger.LogInformation(
                "Titreşim bastırma: {RuleName} yeniden aktif (occurrence #{Count}), " +
                "yeni e-posta/iş emri bastırıldı.",
                existing.RuleName, existing.OccurrenceCount);
        }
        else
        {
            // Zaten ActiveUnack veya ActiveAck → yalnızca sayacı güncelle.
            existing.LastOccurrenceTime = DateTimeOffset.UtcNow;
            existing.OccurrenceCount++;

            await _repository.UpdateOccurrenceAsync(
                existing.Id, existing.LastOccurrenceTime, existing.OccurrenceCount, ct);

            _logger.LogDebug(
                "Alarm devam ediyor: {RuleName} occurrence #{Count}.",
                existing.RuleName, existing.OccurrenceCount);
        }

        // Her iki durumda da olayı yayınla (banner güncellenir).
        await BroadcastAsync(existing, ct);

        // ISA-18.2: E-posta ve iş emri GÖNDERİLMEZ (titreşim bastırma).
    }

    /// <summary>
    /// Alarm temizlenme: Değer eşik + ölü bant altına döndü.
    ///
    /// ISA-18.2 durum akışı:
    ///   - ActiveAck → ClearedAck (tam çözüm, yeniden silahlanmaya hazır)
    ///   - ActiveUnack → ClearedUnack (operatör onayı bekleniyor)
    ///
    /// Kritik: ClearedUnack olayları _openEvents sözlüğünde KALIR.
    /// Böylece değer tekrar eşiği aşarsa yeni olay değil occurrence güncellemesi
    /// yapılır (ISA-18.2 titreşim bastırma). Yalnızca ClearedAck durumunda
    /// sözlükten kaldırılır ve kural yeniden silahlanır.
    /// </summary>
    private async Task ClearAsync(ScadaAlarmRule rule, long eventId, TagValue value, CancellationToken ct)
    {
        var evt = await _repository.GetEventByIdAsync(eventId, ct);

        if (evt is null)
        {
            _openEvents.TryRemove(rule.Id, out _);
            return;
        }

        // Onaylanmışsa doğrudan kapanır; onaylanmamışsa operatör onayı beklenir.
        var wasAcknowledged = evt.State == AlarmStates.ActiveAck;
        evt.State = wasAcknowledged
            ? AlarmStates.ClearedAck
            : AlarmStates.ClearedUnack;
        evt.ClearedAt = DateTimeOffset.UtcNow;

        await _repository.UpdateEventStateAsync(evt, ct);

        // ISA-18.2: Yalnızca ClearedAck durumunda tam çözüm — _openEvents'ten kaldır,
        // kural yeniden silahlanmaya hazır. ClearedUnack ise sözlükte KALIR ki
        // yeniden tetiklemede titreşim bastırma devreye girsin.
        if (evt.State == AlarmStates.ClearedAck)
        {
            _openEvents.TryRemove(rule.Id, out _);
            _logger.LogInformation(
                "Alarm tam çözüldü (ClearedAck): {RuleName} — yeniden silahlanmaya hazır.",
                evt.RuleName);
        }
        else
        {
            _logger.LogInformation(
                "Alarm temizlendi (ClearedUnack): {RuleName} — operatör onayı bekleniyor, " +
                "titreşim bastırma aktif.",
                evt.RuleName);
        }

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