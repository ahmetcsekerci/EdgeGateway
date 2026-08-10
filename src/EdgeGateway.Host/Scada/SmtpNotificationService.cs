using System.Globalization;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using AuthenticationException = MailKit.Security.AuthenticationException;

namespace EdgeGateway.Host.Scada;

/// <summary>Bir e-posta gönderim denemesinin sonucu.</summary>
public sealed class SmtpSendResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int RecipientCount { get; set; }
    public long ElapsedMs { get; set; }
}

/// <summary>
/// Alarm bildirimlerini SMTP üzerinden gönderen servis.
///
/// <b>MailKit</b> (<see cref="MailKit.Net.Smtp.SmtpClient"/>) kullanılır: STARTTLS,
/// implicit SSL/TLS, kimlik doğrulamasız relay ve kendinden imzalı sertifika gibi
/// tüm kurumsal senaryoları güvenilir biçimde destekler. Eski
/// <c>System.Net.Mail.SmtpClient</c> Gmail 587 üzerinde STARTTLS'i doğru
/// yürütmediğinden (<c>MustIssueStartTlsFirst</c>) buraya taşındı.
/// </summary>
public sealed class SmtpNotificationService
{
    private readonly ISmtpSettingsRepository _settings;
    private readonly IUserRepository _users;
    private readonly ILogger<SmtpNotificationService> _logger;

    public SmtpNotificationService(
        ISmtpSettingsRepository settings,
        IUserRepository users,
        ILogger<SmtpNotificationService> logger)
    {
        _settings = settings;
        _users = users;
        _logger = logger;
    }

    /// <summary>
    /// Alarm tetiklendiğinde bildirim e-postası gönderir.
    /// SMTP kapalıysa veya alıcı yoksa sessizce atlanır.
    /// </summary>
    public async Task<SmtpSendResult> SendAlarmEmailAsync(ScadaAlarmEvent evt)
    {
        var cfg = await _settings.GetAsync();

        if (!cfg.Enabled)
        {
            return new SmtpSendResult { Success = false, Message = "SMTP bildirimleri kapalı." };
        }

        // Bildirim filtreleme: statik alıcı listesi + "alarm e-postası al" tercihi açık,
        // etkin ve e-postası dolu kullanıcılar birleştirilir. Tercihi kapalı kullanıcılar
        // hiçbir zaman eklenmez → otomatik alarm/iş emri e-postalarından hariç tutulur.
        cfg.Recipients = await ResolveNotificationRecipientsAsync(cfg.Recipients);

        var subject = $"[{evt.Severity.ToUpperInvariant()}] {evt.RuleName} — {evt.TagId}";
        var body = BuildAlarmHtml(evt);

        var result = await SendAsync(cfg, subject, body);

        if (result.Success)
        {
            _logger.LogInformation(
                "Alarm e-postası gönderildi: {Rule} → {Count} alıcı ({Elapsed}ms)",
                evt.RuleName, result.RecipientCount, result.ElapsedMs);
        }
        else
        {
            _logger.LogError(
                "Alarm e-postası gönderilemedi: {Rule} — {Error}", evt.RuleName, result.Message);
        }

        return result;
    }

    /// <summary>
    /// Test e-postası gönderir. <paramref name="overridePassword"/> verilirse
    /// kayıtlı parola yerine kullanılır (kaydetmeden doğrulama yapılabilsin diye).
    /// <paramref name="testRecipient"/> verilirse global alıcı listesi yerine
    /// yalnızca o adrese gönderilir (operatör tekil hedefe test edebilsin diye).
    /// </summary>
    public async Task<SmtpSendResult> SendTestEmailAsync(
        SmtpSettings? overrideSettings = null,
        string? overridePassword = null,
        string? testRecipient = null,
        CancellationToken ct = default)
    {
        var stored = await _settings.GetAsync(ct);
        var cfg = overrideSettings ?? stored;

        // Never replay a stored SMTP credential to a caller-selected server. A
        // passwordless test may reuse the encrypted password only when the server
        // identity (host, port and username) is the persisted one.
        var allowStoredPasswordFallback = overrideSettings is null
            || (string.Equals(overrideSettings.Host, stored.Host, StringComparison.OrdinalIgnoreCase)
                && overrideSettings.Port == stored.Port
                && string.Equals(overrideSettings.Username, stored.Username, StringComparison.Ordinal));

        // Tekil test hedefi verilirse global alıcıların yerine geçer.
        if (!string.IsNullOrWhiteSpace(testRecipient))
        {
            cfg.Recipients = testRecipient.Trim();
        }

        // Alıcı belirtilmemiş ve yapılandırmada da alıcı yoksa, test e-postası
        // gönderenin kendi adresine (FromEmail) gönderilir. Böylece "Test Gönder"
        // düğmesi yalnızca "alıcı tanımlı değil" yüzünden hataya düşmez.
        if (string.IsNullOrWhiteSpace(cfg.Recipients))
        {
            cfg.Recipients = cfg.FromEmail;
        }

        var subject = "EdgeGateway — SMTP test mesajı";
        var body = BuildTestHtml(cfg);

        // Test her zaman denenmelidir (Enabled=false olsa bile).
        return await SendAsync(
            cfg,
            subject,
            body,
            overridePassword,
            ignoreEnabled: true,
            allowStoredPasswordFallback: allowStoredPasswordFallback,
            ct: ct);
    }

    /// <summary>
    /// Sends a generated report to the explicitly supplied recipients with file
    /// attachments. Unlike alarm delivery, this method never merges user notification
    /// preferences into the target list; the schedule/manual request is authoritative.
    /// </summary>
    public async Task<SmtpSendResult> SendReportEmailAsync(
        IReadOnlyCollection<string> recipients,
        string subject,
        string htmlBody,
        IReadOnlyCollection<string> attachmentPaths,
        CancellationToken ct = default)
    {
        var stored = await _settings.GetAsync(ct);
        var cfg = new SmtpSettings
        {
            Host = stored.Host,
            Port = stored.Port,
            UseSsl = stored.UseSsl,
            EncryptionMode = stored.EncryptionMode,
            AllowSelfSignedCerts = stored.AllowSelfSignedCerts,
            RequireAuth = stored.RequireAuth,
            TimeoutSeconds = stored.TimeoutSeconds,
            Username = stored.Username,
            PasswordEncrypted = stored.PasswordEncrypted,
            FromEmail = stored.FromEmail,
            FromName = stored.FromName,
            Enabled = stored.Enabled,
        };
        cfg.Recipients = string.Join(", ", recipients
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase));

        return await SendAsync(
            cfg,
            subject,
            htmlBody,
            ct: ct,
            attachmentPaths: attachmentPaths);
    }

    // ------------------------------------------------------------------ gönderim

    private async Task<SmtpSendResult> SendAsync(
        SmtpSettings cfg,
        string subject,
        string htmlBody,
        string? overridePassword = null,
        bool ignoreEnabled = false,
        bool allowStoredPasswordFallback = true,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? attachmentPaths = null)
    {
        var started = DateTimeOffset.UtcNow;
        long Elapsed() => (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
        SmtpSendResult Fail(string message) =>
            new() { Success = false, Message = message, ElapsedMs = Elapsed() };

        if (!ignoreEnabled && !cfg.Enabled)
        {
            return Fail("SMTP bildirimleri kapalı.");
        }

        if (string.IsNullOrWhiteSpace(cfg.Host))
        {
            return Fail("SMTP sunucu adresi (host) tanımlı değil.");
        }

        if (string.IsNullOrWhiteSpace(cfg.FromEmail))
        {
            return Fail("Gönderen adresi (from) tanımlı değil.");
        }

        var recipients = ParseRecipients(cfg.Recipients);
        if (recipients.Count == 0)
        {
            return Fail("Alıcı e-posta adresi tanımlı değil.");
        }

        var attachments = attachmentPaths ?? Array.Empty<string>();
        foreach (var path in attachments)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path))
            {
                return Fail($"Rapor eki bulunamadı: {Path.GetFileName(path)}");
            }
        }

        MimeMessage message;
        try
        {
            message = new MimeMessage();
            var fromName = string.IsNullOrWhiteSpace(cfg.FromName) ? "EdgeGateway" : cfg.FromName;
            message.From.Add(new MailboxAddress(fromName, cfg.FromEmail));
            foreach (var recipient in recipients)
            {
                message.To.Add(MailboxAddress.Parse(recipient));
            }
            message.Subject = subject;

            if (attachments.Count == 0)
            {
                message.Body = new TextPart("html") { Text = htmlBody };
            }
            else
            {
                var body = new BodyBuilder { HtmlBody = htmlBody };
                foreach (var path in attachments)
                {
                    body.Attachments.Add(path);
                }
                message.Body = body.ToMessageBody();
            }
        }
        catch (ParseException ex)
        {
            return Fail($"Geçersiz e-posta adresi: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Fail($"Rapor eki hazırlanamadı: {ex.Message}");
        }

        // Override parola yalnızca dolu ise kullanılır. Aynı kayıtlı sunucu test
        // edildiğinde UI'nın boş parola alanı şifreli parolaya güvenle düşebilir;
        // farklı bir hedefte bu geri dönüş yukarıdaki güvenlik bayrağıyla kapatılır.
        var password = !string.IsNullOrWhiteSpace(overridePassword)
            ? overridePassword
            : allowStoredPasswordFallback
                ? await _settings.GetDecryptedPasswordAsync(ct)
                : string.Empty;
        var secureOptions = ResolveSocketOptions(cfg.EncryptionMode, cfg.UseSsl);
        var timeoutMs = Math.Clamp(cfg.TimeoutSeconds <= 0 ? 10 : cfg.TimeoutSeconds, 1, 120) * 1000;

        using var client = new SmtpClient { Timeout = timeoutMs };

        // Kendinden imzalı / güvenilmeyen kurumsal SMTP sertifikalarına izin ver.
        if (cfg.AllowSelfSignedCerts)
        {
            client.ServerCertificateValidationCallback = (_, _, _, _) => true;
        }

        try
        {
            await client.ConnectAsync(cfg.Host, cfg.Port, secureOptions, ct);

            if (cfg.RequireAuth && !string.IsNullOrWhiteSpace(cfg.Username))
            {
                await client.AuthenticateAsync(cfg.Username, NormalizePassword(cfg.Host, password), ct);
            }

            await client.SendAsync(message, ct);
            await client.DisconnectAsync(true, ct);

            return new SmtpSendResult
            {
                Success = true,
                Message = $"{recipients.Count} alıcıya gönderildi.",
                RecipientCount = recipients.Count,
                ElapsedMs = Elapsed(),
            };
        }
        catch (AuthenticationException ex)
        {
            return Fail(
                "Kimlik doğrulama başarısız — kullanıcı adı/parola reddedildi. " +
                "Gmail için 2FA açıksa normal parola değil bir Uygulama Parolası (App Password) " +
                $"kullanın (myaccount.google.com/apppasswords). Ayrıntı: {ex.Message}");
        }
        catch (SslHandshakeException ex)
        {
            return Fail(
                "SSL el sıkışması başarısız — sunucu sertifikası güvenilmiyor. " +
                "Kendinden imzalı sertifika kullanan dahili sunucular için " +
                $"“Kendinden imzalı sertifikalara izin ver” seçeneğini açın. Ayrıntı: {ex.Message}");
        }
        catch (SmtpCommandException ex)
        {
            var hint = ex.ErrorCode == SmtpErrorCode.SenderNotAccepted
                ? " Gönderen adresi sunucu tarafından kabul edilmedi."
                : ex.ErrorCode == SmtpErrorCode.RecipientNotAccepted
                    ? " Alıcı adresi sunucu tarafından reddedildi."
                    : string.Empty;
            return Fail($"SMTP komut hatası ({ex.StatusCode}): {ex.Message}.{hint}");
        }
        catch (SmtpProtocolException ex)
        {
            return Fail(
                $"SMTP protokol hatası: {ex.Message}. Şifreleme modu (STARTTLS / SSL) ile " +
                "sunucu portunun uyumlu olduğundan emin olun (587=STARTTLS, 465=SSL/TLS, 25=düz).");
        }
        catch (OperationCanceledException)
        {
            return Fail($"Bağlantı zaman aşımına uğradı ({timeoutMs / 1000} sn) — host/port erişilebilir mi?");
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    /// <summary>
    /// Kimlik doğrulamadan hemen önce parolayı normalleştirir. Google App Password'leri
    /// görsel olarak dört bloğa ayrılmış üretilir ("abcd efgh ijkl mnop") ancak Gmail
    /// bitişik 16 karakter bekler; bu yüzden Gmail sunucusuna bağlanırken parolanın
    /// içindeki tüm boşluklar temizlenir. Diğer sunucularda parola aynen bırakılır
    /// (bazı kurumsal sistemlerde boşluk anlamlı olabilir).
    /// </summary>
    private static string NormalizePassword(string? host, string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return password;
        }

        if ((host ?? string.Empty).Contains("gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            return new string(password.Where(c => !char.IsWhiteSpace(c)).ToArray());
        }

        return password;
    }

    /// <summary>
    /// Yapılandırılmış şifreleme modunu MailKit <see cref="SecureSocketOptions"/> değerine
    /// eşler. Tanınmayan/boş değer için eski <c>UseSsl</c> bayrağına göre karar verilir
    /// (geriye dönük uyumluluk).
    /// </summary>
    private static SecureSocketOptions ResolveSocketOptions(string? mode, bool legacyUseSsl) =>
        (mode ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "starttls" => SecureSocketOptions.StartTls,
            "starttlswhenavailable" => SecureSocketOptions.StartTlsWhenAvailable,
            "sslonconnect" or "ssl" or "tls" => SecureSocketOptions.SslOnConnect,
            "auto" => SecureSocketOptions.Auto,
            _ => legacyUseSsl ? SecureSocketOptions.Auto : SecureSocketOptions.None,
        };

    private static List<string> ParseRecipients(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new List<string>();
        }

        return raw
            .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => x.Length > 0 && x.Contains('@', StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Otomatik alarm/iş emri e-postalarının nihai alıcı listesini üretir:
    /// statik yapılandırma alıcıları ∪ bildirim tercihi açık, etkin ve e-postası
    /// dolu kullanıcılar. Tercihi kapalı kullanıcılar hiçbir zaman eklenmez.
    /// </summary>
    private async Task<string> ResolveNotificationRecipientsAsync(string? staticRecipients)
    {
        var merged = ParseRecipients(staticRecipients);

        try
        {
            var userEmails = await _users.GetNotificationRecipientsAsync();
            merged.AddRange(userEmails);
        }
        catch (Exception ex)
        {
            // Kullanıcı deposu okunamazsa statik listeyle devam et (bildirim engellenmemeli).
            _logger.LogWarning(ex, "Bildirim alıcıları kullanıcı deposundan çözülemedi; statik liste kullanılıyor.");
        }

        return string.Join(", ", merged
            .Where(x => !string.IsNullOrWhiteSpace(x) && x.Contains('@', StringComparison.Ordinal))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ şablonlar

    private static string SeverityColor(string severity) => severity switch
    {
        AlarmSeverities.Critical => "#dc2626",
        AlarmSeverities.Warning => "#d97706",
        _ => "#2563eb"
    };

    private static string BuildAlarmHtml(ScadaAlarmEvent evt)
    {
        var color = SeverityColor(evt.Severity);
        var ts = evt.TriggeredAt.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

        return $"""
            <!DOCTYPE html>
            <html><body style="margin:0;padding:24px;background:#0f172a;font-family:Segoe UI,Arial,sans-serif;color:#e2e8f0">
              <div style="max-width:560px;margin:0 auto;background:#1e293b;border-radius:12px;overflow:hidden;border:1px solid #334155">
                <div style="background:{color};padding:16px 24px">
                  <div style="font-size:12px;letter-spacing:.08em;text-transform:uppercase;color:rgba(255,255,255,.85)">
                    {Escape(evt.Severity)} alarm · {Escape(evt.AlarmType)}
                  </div>
                  <div style="font-size:20px;font-weight:700;color:#fff;margin-top:4px">{Escape(evt.RuleName)}</div>
                </div>
                <table style="width:100%;border-collapse:collapse;font-size:14px">
                  <tr><td style="padding:12px 24px;color:#94a3b8;width:40%">Etiket</td>
                      <td style="padding:12px 24px;font-family:monospace;color:#f1f5f9">{Escape(evt.TagId)}</td></tr>
                  <tr style="background:#172032"><td style="padding:12px 24px;color:#94a3b8">Tetikleyen değer</td>
                      <td style="padding:12px 24px;font-weight:700;color:{color}">{evt.ValueAtTrigger.ToString("G6", CultureInfo.InvariantCulture)}</td></tr>
                  <tr><td style="padding:12px 24px;color:#94a3b8">Eşik</td>
                      <td style="padding:12px 24px;color:#f1f5f9">{evt.ThresholdValue.ToString("G6", CultureInfo.InvariantCulture)}</td></tr>
                  <tr style="background:#172032"><td style="padding:12px 24px;color:#94a3b8">Zaman</td>
                      <td style="padding:12px 24px;color:#f1f5f9">{ts}</td></tr>
                  <tr><td style="padding:12px 24px;color:#94a3b8">Durum</td>
                      <td style="padding:12px 24px;color:#f1f5f9">{Escape(evt.State)}</td></tr>
                </table>
                <div style="padding:16px 24px;border-top:1px solid #334155;font-size:12px;color:#64748b">
                  EdgeGateway IIoT · bu ileti otomatik olarak oluşturuldu.
                </div>
              </div>
            </body></html>
            """;
    }

    private static string BuildTestHtml(SmtpSettings cfg)
    {
        var ts = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);

        return $"""
            <!DOCTYPE html>
            <html><body style="margin:0;padding:24px;background:#0f172a;font-family:Segoe UI,Arial,sans-serif;color:#e2e8f0">
              <div style="max-width:560px;margin:0 auto;background:#1e293b;border-radius:12px;overflow:hidden;border:1px solid #334155">
                <div style="background:#16a34a;padding:16px 24px">
                  <div style="font-size:20px;font-weight:700;color:#fff">SMTP yapılandırması çalışıyor</div>
                </div>
                <div style="padding:20px 24px;font-size:14px;line-height:1.7">
                  Bu bir test mesajıdır. Bu e-postayı aldıysanız EdgeGateway alarm
                  bildirimlerini gönderebilir.
                  <div style="margin-top:16px;font-family:monospace;font-size:13px;color:#94a3b8">
                    sunucu: {Escape(cfg.Host)}:{cfg.Port}<br/>
                    şifreleme: {Escape(cfg.EncryptionMode)}<br/>
                    kimlik doğrulama: {(cfg.RequireAuth ? "açık" : "kapalı")}<br/>
                    gönderen: {Escape(cfg.FromEmail)}<br/>
                    zaman: {ts}
                  </div>
                </div>
              </div>
            </body></html>
            """;
    }

    /// <summary>HTML enjeksiyonunu önlemek için minimal kaçış.</summary>
    private static string Escape(string? value) =>
        (value ?? string.Empty)
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
}
