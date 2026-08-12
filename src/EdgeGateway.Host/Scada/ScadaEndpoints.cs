using System.Globalization;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EdgeGateway.Host.Scada;

/// <summary>
/// SCADA/HMI REST uç noktaları: ekran düzenleri, alarm kuralları ve olayları,
/// SMTP yapılandırması ve altörneklenmiş geçmiş trend sorguları.
/// </summary>
public static class ScadaEndpoints
{
    public static void MapScadaApi(this WebApplication app)
    {
        // ------------------------------------------------------- Düzenler
        var layouts = app.MapGroup("/api/layouts");
        layouts.MapGet("/", GetLayouts);
        layouts.MapGet("/default/{type}", GetDefaultLayout);
        layouts.MapGet("/{id}", GetLayout);
        layouts.MapPost("/", SaveLayout);
        layouts.MapPut("/{id}", SaveLayoutById);
        layouts.MapPost("/{id}/default", SetDefaultLayout);
        layouts.MapDelete("/{id}", DeleteLayout);

        // C8 canonical alarm API. The older /api/alarm-rules and /api/alarm-events
        // routes below are read/write adapters to these same services and tables.
        var alarms = app.MapGroup("/api/alarms");
        alarms.MapGet("/definitions", GetAlarmRules);
        alarms.MapGet("/definitions/{id}", GetAlarmRule);
        alarms.MapPost("/definitions", SaveAlarmRule);
        alarms.MapPut("/definitions/{id}", SaveAlarmRuleById);
        alarms.MapDelete("/definitions/{id}", DeleteAlarmRule);
        alarms.MapGet("/active", GetActiveAlarmEvents);
        alarms.MapGet("/history", GetAlarmEventHistory);
        alarms.MapGet("/summary", GetAlarmEventSummary);
        alarms.MapPost("/{id:long}/acknowledge", AcknowledgeAlarmEvent);
        alarms.MapPost("/acknowledge", AcknowledgeAllAlarmEvents);
        alarms.MapPost("/{id:long}/shelve", ShelveEvent);
        alarms.MapPost("/{id:long}/unshelve", UnshelveEvent);
        alarms.MapPost("/definitions/{id}/suppress", SuppressRule);
        alarms.MapPost("/definitions/{id}/unsuppress", UnsuppressRule);

        // ------------------------------------------- SCADA alarm kuralları
        var rules = app.MapGroup("/api/alarm-rules");
        rules.MapGet("/", GetAlarmRules);
        rules.MapGet("/{id}", GetAlarmRule);
        rules.MapPost("/", SaveAlarmRule);
        rules.MapPut("/{id}", SaveAlarmRuleById);
        rules.MapDelete("/{id}", DeleteAlarmRule);

        // ------------------------------------------- SCADA alarm olayları
        var events = app.MapGroup("/api/alarm-events");
        events.MapGet("/active", GetActiveAlarmEvents);
        events.MapGet("/history", GetAlarmEventHistory);
        events.MapGet("/summary", GetAlarmEventSummary);
        events.MapPost("/{id:long}/ack", AcknowledgeAlarmEvent);
        events.MapPost("/ack-all", AcknowledgeAllAlarmEvents);
        events.MapPost("/{id:long}/shelve", ShelveEvent);
        events.MapPost("/{id:long}/unshelve", UnshelveEvent);

        // Alarm kuralı bastırma
        rules.MapPost("/{id}/suppress", SuppressRule);
        rules.MapPost("/{id}/unsuppress", UnsuppressRule);

        // ------------------------------------------------------------ SMTP
        var smtp = app.MapGroup("/api/smtp");
        smtp.MapGet("/", GetSmtpSettings);
        smtp.MapPut("/", SaveSmtpSettings);
        smtp.MapPost("/test", TestSmtp);

        // --------------------------------------------------------- Geçmiş
        app.MapGet("/api/history/trend", GetTrend);
        app.MapGet("/api/history/aggregate", GetAggregate);
        app.MapGet("/api/history", GetTagHistory);

        // ------------------------------------------------ Kontrol (SBO + yazma)
        app.MapPost("/api/tags/{id:long}/select", SelectForWrite);
        app.MapPost("/api/tags/{id:long}/write", WriteTag);
        app.MapGet("/api/tags/write-logs", GetWriteLogs);

        // ------------------------------------------ Hesaplanan etiketler
        app.MapPost("/api/tags/expression/test", TestExpression);
        app.MapPost("/api/tags/expression/validate", ValidateExpression);

        // ---------------------------------------------- Kiosk profilleri
        var kiosk = app.MapGroup("/api/kiosk-configs");
        kiosk.MapGet("/", GetKioskConfigs);
        kiosk.MapGet("/default/{type}", GetDefaultKioskConfig);
        kiosk.MapPost("/", SaveKioskConfig);
        kiosk.MapDelete("/{id}", DeleteKioskConfig);
    }

    public static int NormalizeShelfDurationMinutes(int minutes) => Math.Clamp(minutes, 1, 1440);
    public static int NormalizeSuppressionDurationMinutes(int minutes) => Math.Clamp(minutes, 1, 10080);

    // ======================================================= Kontrol (yazma)

    /// <summary>
    /// POST /api/tags/{id}/write  —  { "value": 123.45 }
    ///
    /// GÜVENLİK: JwtAuthMiddleware tarafından korunur (geçersiz/eksik token → 401,
    /// Operator altı rol → 403). Denetim kaydına yazılan kullanıcı kimliği gövdeden
    /// DEĞİL doğrulanmış JWT'den (<see cref="HttpContext.User"/>) alınır.
    /// Select-Before-Operate onayı istemcide alınır; sunucu ayrıca erişim (writable)
    /// denetimi yapar ve her denemeyi kaydeder.
    /// </summary>
    /// <summary>
    /// POST /api/tags/{id}/select — { "value": 123.45 }  (Select-Before-Operate 1. adım)
    /// Yazma niyetini sunucuda kaydeder ve tek kullanımlık, süreli bir SBO belirteci
    /// döndürür. Yalnızca yazılabilir (writable, hesaplanmamış) etiketler için başarılıdır.
    /// </summary>
    private static async Task<IResult> SelectForWrite(
        HttpContext httpContext,
        SboTokenStore sbo,
        ITagRepository tags,
        long id,
        TagWriteRequest request,
        CancellationToken ct)
    {
        if (!double.IsFinite(request.Value))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Değer sonlu bir sayı olmalıdır." });
        }

        var tag = await tags.GetByIdAsync(id, ct);
        if (tag is null)
        {
            return Results.NotFound(new ErrorResponse { Error = "Etiket bulunamadı." });
        }
        if (tag.IsCalculated || !tag.Writable)
        {
            return Results.Json(
                new ErrorResponse { Error = "Etiket yazılabilir değil (salt okunur veya hesaplanan)." },
                statusCode: 403);
        }

        var user = JwtIdentity.ResolveUser(httpContext.User);
        var (token, expiresIn) = sbo.Select(id, request.Value, user);
        return Results.Ok(new SboSelectResponse
        {
            Token = token,
            ExpiresInSeconds = expiresIn,
            TagId = tag.TagId,
            Value = request.Value,
        });
    }

    /// <summary>
    /// POST /api/tags/{id}/write  —  { "value": 123.45, "token": "..." }  (SBO 2. adım)
    ///
    /// GÜVENLİK: JwtAuthMiddleware tarafından korunur (geçersiz/eksik token → 401,
    /// Operator altı rol → 403). Denetim kaydına yazılan kullanıcı kimliği gövdeden
    /// DEĞİL doğrulanmış JWT'den alınır. Sunucu tarafında ZORUNLU Select-Before-Operate:
    /// yazma yalnızca aynı etiket/değer/kullanıcı için önceden alınmış GEÇERLİ bir SBO
    /// belirteciyle kabul edilir (belirteç tek kullanımlıktır ve süre aşımına uğrar).
    /// </summary>
    private static async Task<IResult> WriteTag(
        HttpContext httpContext,
        TagWriteService writer,
        SboTokenStore sbo,
        long id,
        TagWriteRequest request,
        CancellationToken ct)
    {
        if (!double.IsFinite(request.Value))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Değer sonlu bir sayı olmalıdır." });
        }

        // Kimlik yalnızca doğrulanmış token'dan alınır — gövdedeki userId yok sayılır.
        var user = JwtIdentity.ResolveUser(httpContext.User);

        // Sunucu tarafı SBO zorunluluğu: geçerli bir seçim (arm) belirteci olmadan yazma yok.
        if (!sbo.TryConsume(request.Token, id, request.Value, user))
        {
            return Results.Json(
                new ErrorResponse
                {
                    Error = "Select-Before-Operate: geçersiz ya da süresi dolmuş seçim. " +
                            "Önce POST /api/tags/{id}/select ile yazmayı onaylayın.",
                },
                statusCode: 409);
        }

        var result = await writer.WriteAsync(id, request.Value, user, ct);

        // Erişim reddi (salt-okunur / hesaplanan etiket) 403 döner.
        return result.Success ? Results.Ok(result) : Results.Json(result, statusCode: 403);
    }

    private static async Task<IResult> GetWriteLogs(
        TagWriteService writer, string? tagId, int? limit, CancellationToken ct)
        => Results.Ok(await writer.GetAuditLogAsync(tagId, limit ?? 200, ct));

    // ================================================= Hesaplanan etiketler

    /// <summary>Canlı değerlerle ifadeyi test eder.</summary>
    private static IResult TestExpression(
        CalculatedTagEvaluator evaluator, ExpressionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Expression))
        {
            return Results.BadRequest(new ErrorResponse { Error = "İfade boş olamaz." });
        }
        return Results.Ok(evaluator.Test(request.Expression));
    }

    /// <summary>Yalnızca sözdizimini doğrular (canlı değer gerekmez).</summary>
    private static IResult ValidateExpression(ExpressionRequest request)
    {
        var result = ExpressionEvaluator.Validate(request.Expression);
        return Results.Ok(new ExpressionTestResult
        {
            Valid = result.Success,
            Evaluated = false,
            Error = result.Error,
            ReferencedTags = ExpressionEvaluator.ExtractTagReferences(request.Expression).ToList(),
        });
    }

    // ===================================================== Kiosk profilleri

    private static async Task<IResult> GetKioskConfigs(
        KioskConfigRepository repo, string? type, CancellationToken ct)
        => Results.Ok(await repo.GetAllAsync(type, ct));

    private static async Task<IResult> GetDefaultKioskConfig(
        KioskConfigRepository repo, string type, CancellationToken ct)
    {
        var cfg = await repo.GetDefaultAsync(type, ct);
        return cfg is null ? Results.NoContent() : Results.Ok(cfg);
    }

    private static async Task<IResult> SaveKioskConfig(
        KioskConfigRepository repo, KioskConfig config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.Name))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Profil adı zorunludur." });
        }

        if (!KioskModes.IsValid(config.Mode))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz mode '{config.Mode}'. Beklenen: single | carousel."
            });
        }

        if (!LayoutTypes.IsValid(config.LayoutType))
        {
            return Results.BadRequest(new ErrorResponse { Error = $"Geçersiz layoutType '{config.LayoutType}'." });
        }

        if (config.Mode == KioskModes.Carousel && config.LayoutIds.Count < 2)
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = "Karusel modu en az iki ekran gerektirir."
            });
        }

        if (config.LayoutIds.Count == 0)
        {
            return Results.BadRequest(new ErrorResponse { Error = "En az bir ekran seçilmelidir." });
        }

        return Results.Ok(await repo.SaveAsync(config, ct));
    }

    private static async Task<IResult> DeleteKioskConfig(
        KioskConfigRepository repo, string id, CancellationToken ct)
        => await repo.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound();

    // ============================================================ Düzenler

    private static async Task<IResult> GetLayouts(
        IScadaLayoutRepository repo, string? type, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(type) && !LayoutTypes.IsValid(type))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz type '{type}'. Beklenen: scada_process | executive_dashboard."
            });
        }

        return Results.Ok(await repo.GetAllAsync(type, ct));
    }

    private static async Task<IResult> GetDefaultLayout(
        IScadaLayoutRepository repo, string type, CancellationToken ct)
    {
        if (!LayoutTypes.IsValid(type))
        {
            return Results.BadRequest(new ErrorResponse { Error = $"Geçersiz type '{type}'." });
        }

        var layout = await repo.GetDefaultAsync(type, ct);
        return layout is null ? Results.NoContent() : Results.Ok(layout);
    }

    private static async Task<IResult> GetLayout(
        IScadaLayoutRepository repo, string id, CancellationToken ct)
    {
        var layout = await repo.GetByIdAsync(id, ct);
        return layout is null ? Results.NotFound() : Results.Ok(layout);
    }

    private static async Task<IResult> SaveLayout(
        IScadaLayoutRepository repo, ScadaLayout layout, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(layout.Name))
        {
            return Results.BadRequest(new ErrorResponse { Error = "Ekran adı zorunludur." });
        }

        if (!LayoutTypes.IsValid(layout.Type))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz type '{layout.Type}'. Beklenen: scada_process | executive_dashboard."
            });
        }

        if (string.IsNullOrWhiteSpace(layout.LayoutJson))
        {
            layout.LayoutJson = "[]";
        }

        return Results.Ok(await repo.SaveAsync(layout, ct));
    }

    private static Task<IResult> SaveLayoutById(
        IScadaLayoutRepository repo, string id, ScadaLayout layout, CancellationToken ct)
    {
        layout.Id = id;
        return SaveLayout(repo, layout, ct);
    }

    private static async Task<IResult> SetDefaultLayout(
        IScadaLayoutRepository repo, string id, CancellationToken ct)
    {
        return await repo.SetDefaultAsync(id, ct) ? Results.Ok() : Results.NotFound();
    }

    private static async Task<IResult> DeleteLayout(
        IScadaLayoutRepository repo, string id, CancellationToken ct)
    {
        return await repo.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound();
    }

    // ===================================================== Alarm kuralları

    private static async Task<IResult> GetAlarmRules(IScadaAlarmRepository repo, CancellationToken ct)
        => Results.Ok(await repo.GetRulesAsync(ct));

    private static async Task<IResult> GetAlarmRule(
        IScadaAlarmRepository repo, string id, CancellationToken ct)
    {
        var rule = await repo.GetRuleByIdAsync(id, ct);
        return rule is null ? Results.NotFound() : Results.Ok(rule);
    }

    private static async Task<IResult> SaveAlarmRule(
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        ScadaAlarmRule rule,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rule.TagId) && (string.IsNullOrWhiteSpace(rule.AssetId) || string.IsNullOrWhiteSpace(rule.SemanticRole)))
        {
            return Results.BadRequest(new ErrorResponse { Error = "TagId or AssetId + SemanticRole is required." });
        }

        if (!AlarmSeverities.IsValid(rule.Severity))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz severity '{rule.Severity}'. Beklenen: Info | Warning | Critical."
            });
        }

        if (!AlarmTypes.IsValid(rule.AlarmType))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = $"Geçersiz alarmType '{rule.AlarmType}'. " +
                        "Beklenen: HighHigh | High | Low | LowLow | DigitalMatch."
            });
        }

        if (rule.DelayOnSeconds < 0 || rule.DelayOffSeconds < 0)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Alarm delays cannot be negative." });
        }

        if (rule.Deadband < 0)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Deadband negatif olamaz." });
        }

        var saved = await repo.SaveRuleAsync(rule, ct);

        // Değerlendirici önbelleğini tazele — kural anında etkili olsun.
        await evaluator.ReloadRulesAsync(ct);

        return Results.Ok(saved);
    }

    private static Task<IResult> SaveAlarmRuleById(
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        string id,
        ScadaAlarmRule rule,
        CancellationToken ct)
    {
        rule.Id = id;
        return SaveAlarmRule(repo, evaluator, rule, ct);
    }

    private static async Task<IResult> DeleteAlarmRule(
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        string id,
        CancellationToken ct)
    {
        var deleted = await repo.DeleteRuleAsync(id, ct);
        if (deleted)
        {
            await evaluator.ReloadRulesAsync(ct);
        }
        return deleted ? Results.NoContent() : Results.NotFound();
    }

    // ====================================================== Alarm olayları

    private static async Task<IResult> GetActiveAlarmEvents(IScadaAlarmRepository repo, CancellationToken ct)
        => Results.Ok(await repo.GetActiveEventsAsync(ct));

    private static async Task<IResult> GetAlarmEventHistory(
        IScadaAlarmRepository repo, int? limit, CancellationToken ct)
        => Results.Ok(await repo.GetEventHistoryAsync(limit ?? 200, ct));

    private static async Task<IResult> GetAlarmEventSummary(IScadaAlarmRepository repo, CancellationToken ct)
        => Results.Ok(await repo.GetSummaryAsync(ct));

    private static async Task<IResult> AcknowledgeAlarmEvent(
        HttpContext context,
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        long id,
        AckRequest? request,
        CancellationToken ct)
    {
        _ = request; // Body actor is retained only for wire compatibility; never trusted.
        var evt = await repo.AcknowledgeAsync(id, JwtIdentity.ResolveUser(context.User), ct);
        if (evt is null)
        {
            return Results.NotFound();
        }

        // Onay durumunu tüm operatör istasyonlarına anında yansıt.
        await evaluator.BroadcastAsync(evt, ct);
        return Results.Ok(evt);
    }

    private static async Task<IResult> AcknowledgeAllAlarmEvents(
        HttpContext context,
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        AckRequest? request,
        CancellationToken ct)
    {
        _ = request;
        var count = await repo.AcknowledgeAllAsync(JwtIdentity.ResolveUser(context.User), ct);

        foreach (var evt in await repo.GetActiveEventsAsync(ct))
        {
            await evaluator.BroadcastAsync(evt, ct);
        }

        return Results.Ok(new AckAllResponse { Acknowledged = count });
    }

    // =========================================== Rafa Kaldırma & Bastırma

    /// <summary>
    /// POST /api/alarm-events/{id}/shelve
    /// Alarmı belirtilen süreyle rafa kaldırır.
    /// Gövde: { "durationMinutes": 60, "reason": "Bakım çalışması" }
    /// </summary>
    private static async Task<IResult> ShelveEvent(
        HttpContext context,
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        long id,
        ShelveRequest request,
        CancellationToken ct)
    {
        var duration = NormalizeShelfDurationMinutes(request.DurationMinutes); // 1dk - 24sa
        var until = DateTimeOffset.UtcNow.AddMinutes(duration);

        var actor = JwtIdentity.ResolveUser(context.User);
        var ok = await repo.ShelveAsync(id, until, actor, request.Reason, ct);
        if (!ok)
        {
            return Results.NotFound(new ErrorResponse { Error = "Alarm olayı bulunamadı." });
        }

        // Güncel olayı yayınla (raf durumunu istemcilere bildir).
        var evt = await repo.GetEventByIdAsync(id, ct);
        if (evt is not null)
        {
            await evaluator.BroadcastAsync(evt, ct);
        }

        return Results.Ok(new { id, shelvedUntil = until });
    }

    /// <summary>
    /// POST /api/alarm-events/{id}/unshelve
    /// Raf kaldırmayı manuel olarak iptal eder.
    /// </summary>
    private static async Task<IResult> UnshelveEvent(
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        long id,
        CancellationToken ct)
    {
        var ok = await repo.UnshelveAsync(id, ct);
        if (!ok)
        {
            return Results.NotFound(new ErrorResponse { Error = "Alarm olayı bulunamadı." });
        }

        var evt = await repo.GetEventByIdAsync(id, ct);
        if (evt is not null)
        {
            await evaluator.BroadcastAsync(evt, ct);
        }

        return Results.Ok(new { id, unshelved = true });
    }

    /// <summary>
    /// POST /api/alarm-rules/{id}/suppress
    /// Alarm kuralını belirtilen süreyle bastırır.
    /// Gövde: { "durationMinutes": 120, "reason": "Planlı bakım" }
    /// </summary>
    private static async Task<IResult> SuppressRule(
        HttpContext context,
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        string id,
        SuppressRequest request,
        CancellationToken ct)
    {
        var duration = NormalizeSuppressionDurationMinutes(request.DurationMinutes); // 1dk - 7 gün
        var until = DateTimeOffset.UtcNow.AddMinutes(duration);

        var actor = JwtIdentity.ResolveUser(context.User);
        var ok = await repo.SuppressRuleAsync(id, until, actor, request.Reason, ct);
        if (!ok)
        {
            return Results.NotFound(new ErrorResponse { Error = "Alarm kuralı bulunamadı." });
        }

        // Değerlendirici önbelleğini tazele — bastırma anında etkili olsun.
        await evaluator.ReloadRulesAsync(ct);

        return Results.Ok(new { ruleId = id, suppressUntil = until, suppressedBy = actor });
    }

    /// <summary>
    /// POST /api/alarm-rules/{id}/unsuppress
    /// Kural bastırmasını manuel olarak kaldırır.
    /// </summary>
    private static async Task<IResult> UnsuppressRule(
        IScadaAlarmRepository repo,
        AlarmEvaluatorService evaluator,
        string id,
        CancellationToken ct)
    {
        var ok = await repo.UnsuppressRuleAsync(id, ct);
        if (!ok)
        {
            return Results.NotFound(new ErrorResponse { Error = "Alarm kuralı bulunamadı." });
        }

        await evaluator.ReloadRulesAsync(ct);

        return Results.Ok(new { ruleId = id, unsuppressed = true });
    }

    // ================================================================ SMTP

    private static async Task<IResult> GetSmtpSettings(ISmtpSettingsRepository repo, CancellationToken ct)
    {
        var settings = await repo.GetAsync(ct);

        // Parola ASLA istemciye dönmez; yalnızca ayarlanmış olup olmadığı bildirilir.
        return Results.Ok(new SmtpSettingsDto
        {
            Host = settings.Host,
            Port = settings.Port,
            UseSsl = settings.UseSsl,
            EncryptionMode = settings.EncryptionMode,
            AllowSelfSignedCerts = settings.AllowSelfSignedCerts,
            RequireAuth = settings.RequireAuth,
            TimeoutSeconds = settings.TimeoutSeconds,
            Username = settings.Username,
            FromEmail = settings.FromEmail,
            FromName = settings.FromName,
            Recipients = settings.Recipients,
            Enabled = settings.Enabled,
            HasPassword = !string.IsNullOrEmpty(settings.PasswordEncrypted),
        });
    }

    private static async Task<IResult> SaveSmtpSettings(
        ISmtpSettingsRepository repo, SmtpSettingsDto dto, CancellationToken ct)
    {
        if (dto.Port is < 1 or > 65535)
        {
            return Results.BadRequest(new ErrorResponse { Error = "Port 1-65535 aralığında olmalıdır." });
        }

        var mode = CanonicalEncryptionMode(dto.EncryptionMode);

        var settings = new SmtpSettings
        {
            Host = dto.Host.Trim(),
            Port = dto.Port,
            // Eski bayrak, yeni moddan türetilir (None dışındaki her mod şifrelidir).
            UseSsl = !string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase),
            EncryptionMode = mode,
            AllowSelfSignedCerts = dto.AllowSelfSignedCerts,
            RequireAuth = dto.RequireAuth,
            TimeoutSeconds = dto.TimeoutSeconds is < 1 or > 120 ? 10 : dto.TimeoutSeconds,
            Username = dto.Username.Trim(),
            FromEmail = dto.FromEmail.Trim(),
            FromName = dto.FromName.Trim(),
            Recipients = dto.Recipients.Trim(),
            Enabled = dto.Enabled,
        };

        // Password boş gelirse mevcut şifreli parola korunur.
        var saved = await repo.SaveAsync(settings, dto.Password, ct);

        return Results.Ok(new SmtpSettingsDto
        {
            Host = saved.Host,
            Port = saved.Port,
            UseSsl = saved.UseSsl,
            EncryptionMode = saved.EncryptionMode,
            AllowSelfSignedCerts = saved.AllowSelfSignedCerts,
            RequireAuth = saved.RequireAuth,
            TimeoutSeconds = saved.TimeoutSeconds,
            Username = saved.Username,
            FromEmail = saved.FromEmail,
            FromName = saved.FromName,
            Recipients = saved.Recipients,
            Enabled = saved.Enabled,
            HasPassword = !string.IsNullOrEmpty(saved.PasswordEncrypted),
        });
    }

    /// <summary>DTO'dan gelen şifreleme modunu bilinen bir kanonik değere sabitler.</summary>
    private static string CanonicalEncryptionMode(string? raw) =>
        (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "none" => "None",
            "starttls" => "StartTls",
            "starttlswhenavailable" => "StartTlsWhenAvailable",
            "sslonconnect" or "ssl" or "tls" => "SslOnConnect",
            _ => "Auto",
        };

    private static async Task<IResult> TestSmtp(
        SmtpNotificationService notifier, SmtpSettingsDto? dto, CancellationToken ct)
    {
        // Gövde gönderilirse kaydetmeden o ayarlarla dene.
        SmtpSettings? overrideSettings = null;
        if (dto is not null && !string.IsNullOrWhiteSpace(dto.Host))
        {
            var mode = CanonicalEncryptionMode(dto.EncryptionMode);
            overrideSettings = new SmtpSettings
            {
                Host = dto.Host.Trim(),
                Port = dto.Port,
                UseSsl = !string.Equals(mode, "None", StringComparison.OrdinalIgnoreCase),
                EncryptionMode = mode,
                AllowSelfSignedCerts = dto.AllowSelfSignedCerts,
                RequireAuth = dto.RequireAuth,
                TimeoutSeconds = dto.TimeoutSeconds is < 1 or > 120 ? 10 : dto.TimeoutSeconds,
                Username = dto.Username.Trim(),
                FromEmail = dto.FromEmail.Trim(),
                FromName = dto.FromName.Trim(),
                Recipients = dto.Recipients.Trim(),
                Enabled = true,
            };
        }

        // Parola boş gelirse SendAsync kayıtlı (şifreli) parolaya düşer; böylece
        // operatör parolayı yeniden girmeden kayıtlı ayarları test edebilir.
        var result = await notifier.SendTestEmailAsync(
            overrideSettings, dto?.Password, dto?.TestRecipientEmail, ct);
        return Results.Ok(result);
    }

    // ============================================================= Geçmiş

    /// <summary>
    /// GET /api/history/trend?tagIds=a,b&amp;from=…&amp;to=…&amp;maxPoints=1000
    /// Zaman aralığı verilmezse son 1 saat kullanılır.
    /// </summary>
    private static async Task<IResult> GetTrend(
        HistoryQueryService history,
        string? tagIds,
        string? from,
        string? to,
        int? maxPoints,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tagIds))
        {
            return Results.BadRequest(new ErrorResponse
            {
                Error = "tagIds zorunludur (virgülle ayrılmış etiket listesi)."
            });
        }

        var toTime = ParseTime(to) ?? DateTimeOffset.UtcNow;
        var fromTime = ParseTime(from) ?? toTime.AddHours(-1);

        if (fromTime >= toTime)
        {
            return Results.BadRequest(new ErrorResponse { Error = "'from', 'to' değerinden küçük olmalıdır." });
        }

        var ids = tagIds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .Take(20) // Tek grafikte makul üst sınır
            .ToList();

        var response = new TrendResponse
        {
            From = fromTime,
            To = toTime,
            MaxPoints = Math.Clamp(maxPoints ?? 1000, 10, 5000),
        };

        foreach (var id in ids)
        {
            response.Series.Add(await history.GetTrendAsync(id, fromTime, toTime, response.MaxPoints, ct));
        }

        return Results.Ok(response);
    }

    /// <summary>
    /// GET /api/history/aggregate?tagIds=a,b&amp;from=…&amp;to=…&amp;bucketSeconds=300
    /// Zaman-kovalı toplama: her kova için sayım/min/max/ortalama. Uzun aralıkları
    /// (gün/hafta) ham noktaya boğulmadan özetler. Aralık verilmezse son 24 saat;
    /// bucketSeconds verilmezse 300sn (5 dk). Kova 5sn–86400sn (1 gün) ile sınırlıdır.
    /// </summary>
    private static async Task<IResult> GetAggregate(
        HistoryQueryService history,
        string? tagIds,
        string? from,
        string? to,
        int? bucketSeconds,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tagIds))
        {
            return Results.BadRequest(new ErrorResponse { Error = "tagIds zorunludur (virgülle ayrılmış)." });
        }

        var toTime = ParseTime(to) ?? DateTimeOffset.UtcNow;
        var fromTime = ParseTime(from) ?? toTime.AddHours(-24);
        if (fromTime >= toTime)
        {
            return Results.BadRequest(new ErrorResponse { Error = "'from', 'to' değerinden küçük olmalıdır." });
        }

        var ids = tagIds
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .Take(20)
            .ToList();

        var bucket = Math.Clamp(bucketSeconds ?? 300, 5, 86400);
        var result = await history.AggregateAsync(ids, fromTime, toTime, bucket, ct);
        return Results.Ok(result);
    }

    /// <summary>
    /// GET /api/history?tagId=…&amp;from=…&amp;to=…&amp;maxPoints=1000
    /// Tek bir etiketin altörneklenmiş geçmiş serisini döndürür (Tag Detay görünümü).
    /// Zaman aralığı verilmezse son 1 saat kullanılır. Yanıt <see cref="TrendSeries"/>:
    /// { tagId, rawCount, min, max, avg, last, points[] }.
    /// </summary>
    private static async Task<IResult> GetTagHistory(
        HistoryQueryService history,
        string? tagId,
        string? from,
        string? to,
        int? maxPoints,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tagId))
        {
            return Results.BadRequest(new ErrorResponse { Error = "tagId zorunludur." });
        }

        var toTime = ParseTime(to) ?? DateTimeOffset.UtcNow;
        var fromTime = ParseTime(from) ?? toTime.AddHours(-1);

        if (fromTime >= toTime)
        {
            return Results.BadRequest(new ErrorResponse { Error = "'from', 'to' değerinden küçük olmalıdır." });
        }

        var series = await history.GetTrendAsync(
            tagId, fromTime, toTime, Math.Clamp(maxPoints ?? 1000, 10, 5000), ct);

        return Results.Ok(series);
    }

    private static DateTimeOffset? ParseTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        return DateTimeOffset.TryParse(
            value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
    }
}

// ------------------------------------------------------------------- DTO'lar

/// <summary>Etiket yazma (kontrol komutu) / SBO seçim isteği.</summary>
public sealed class TagWriteRequest
{
    public double Value { get; set; }

    /// <summary>Komutu veren operatör (denetim izi için).</summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Select-Before-Operate belirteci. /write için zorunludur; /select tarafından
    /// döndürülen tek kullanımlık, süreli belirteç buraya konur.
    /// </summary>
    public string? Token { get; set; }
}

/// <summary>SBO "select" (arm) yanıtı — tek kullanımlık belirteç ve süresi.</summary>
public sealed class SboSelectResponse
{
    public string Token { get; set; } = string.Empty;
    public int ExpiresInSeconds { get; set; }
    public string TagId { get; set; } = string.Empty;
    public double Value { get; set; }
}

/// <summary>İfade test/doğrulama isteği.</summary>
public sealed class ExpressionRequest
{
    public string Expression { get; set; } = string.Empty;
}

/// <summary>Alarm onaylama isteği.</summary>
public sealed class AckRequest
{
    public string? AcknowledgedBy { get; set; }
}

/// <summary>Toplu onaylama yanıtı.</summary>
public sealed class AckAllResponse
{
    public int Acknowledged { get; set; }
}

/// <summary>Alarm rafa kaldırma (shelve) isteği.</summary>
public sealed class ShelveRequest
{
    /// <summary>Raf süresi (dakika). 1-1440 arası (1dk - 24sa).</summary>
    public int DurationMinutes { get; set; } = 60;

    /// <summary>
    /// Geriye dönük kablo uyumluluğu için kabul edilir fakat güvenilmez ve
    /// kullanılmaz; aktör doğrulanmış JWT principal'ından alınır.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>Raf kaldırma nedeni (opsiyonel).</summary>
    public string? Reason { get; set; }
}

/// <summary>Alarm kuralı bastırma (suppress) isteği.</summary>
public sealed class SuppressRequest
{
    /// <summary>Bastırma süresi (dakika). 1-10080 arası (1dk - 7 gün).</summary>
    public int DurationMinutes { get; set; } = 120;

    /// <summary>Bastırma nedeni (örn. "Planlı bakım").</summary>
    public string? Reason { get; set; }
}

/// <summary>
/// SMTP ayarlarının kablo formatı. <see cref="Password"/> yalnızca
/// istemciden sunucuya gider; yanıtlarda daima null'dır.
/// </summary>
public sealed class SmtpSettingsDto
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;

    /// <summary>Şifreleme modu: Auto · StartTls · SslOnConnect · None.</summary>
    public string EncryptionMode { get; set; } = "Auto";

    /// <summary>Kendinden imzalı / güvenilmeyen SSL sertifikalarına izin ver.</summary>
    public bool AllowSelfSignedCerts { get; set; }

    /// <summary>Kimlik doğrulama gerektir (kapalıysa kullanıcı adı/parola atlanır).</summary>
    public bool RequireAuth { get; set; } = true;

    /// <summary>Bağlan/gönder zaman aşımı (saniye).</summary>
    public int TimeoutSeconds { get; set; } = 10;

    public string Username { get; set; } = string.Empty;

    /// <summary>Yalnızca yazma. Boş bırakılırsa kayıtlı parola korunur.</summary>
    public string? Password { get; set; }

    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = "EdgeGateway";
    public string Recipients { get; set; } = string.Empty;
    public bool Enabled { get; set; }

    /// <summary>Kayıtlı bir parola var mı? (Parolanın kendisi dönmez.)</summary>
    public bool HasPassword { get; set; }

    /// <summary>
    /// Yalnızca /smtp/test için: verilirse global alıcılar yerine bu tekil
    /// adrese test gönderilir. Kalıcı yapılandırmaya yazılmaz.
    /// </summary>
    public string? TestRecipientEmail { get; set; }
}
