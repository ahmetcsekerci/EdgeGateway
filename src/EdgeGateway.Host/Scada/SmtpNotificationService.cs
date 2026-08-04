using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;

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
/// <see cref="System.Net.Mail.SmtpClient"/> kullanılır: .NET tabanındadır,
/// ek paket gerektirmez ve Native AOT ile uyumludur. Modern OAuth2 akışları
/// gerekiyorsa MailKit'e geçilmelidir (yol haritasına bakınız).
/// </summary>
public sealed class SmtpNotificationService
{
    private readonly ISmtpSettingsRepository _settings;
    private readonly ILogger<SmtpNotificationService> _logger;

    public SmtpNotificationService(
        ISmtpSettingsRepository settings,
        ILogger<SmtpNotificationService> logger)
    {
        _settings = settings;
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
    /// </summary>
    public async Task<SmtpSendResult> SendTestEmailAsync(
        SmtpSettings? overrideSettings = null,
        string? overridePassword = null)
    {
        var cfg = overrideSettings ?? await _settings.GetAsync();

        var subject = "EdgeGateway — SMTP test mesajı";
        var body = BuildTestHtml(cfg);

        // Test her zaman denenmelidir (Enabled=false olsa bile).
        return await SendAsync(cfg, subject, body, overridePassword, ignoreEnabled: true);
    }

    // ------------------------------------------------------------------ gönderim

    private async Task<SmtpSendResult> SendAsync(
        SmtpSettings cfg,
        string subject,
        string htmlBody,
        string? overridePassword = null,
        bool ignoreEnabled = false)
    {
        var started = DateTimeOffset.UtcNow;

        if (!ignoreEnabled && !cfg.Enabled)
        {
            return new SmtpSendResult { Success = false, Message = "SMTP bildirimleri kapalı." };
        }

        if (string.IsNullOrWhiteSpace(cfg.Host))
        {
            return new SmtpSendResult { Success = false, Message = "SMTP sunucu adresi (host) tanımlı değil." };
        }

        if (string.IsNullOrWhiteSpace(cfg.FromEmail))
        {
            return new SmtpSendResult { Success = false, Message = "Gönderen adresi (from) tanımlı değil." };
        }

        var recipients = ParseRecipients(cfg.Recipients);
        if (recipients.Count == 0)
        {
            return new SmtpSendResult { Success = false, Message = "Alıcı e-posta adresi tanımlı değil." };
        }

        var password = overridePassword ?? await _settings.GetDecryptedPasswordAsync();

        try
        {
            using var client = new SmtpClient(cfg.Host, cfg.Port)
            {
                EnableSsl = cfg.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 20_000,
            };

            if (!string.IsNullOrWhiteSpace(cfg.Username))
            {
                client.Credentials = new NetworkCredential(cfg.Username, password);
                client.UseDefaultCredentials = false;
            }

            using var message = new MailMessage
            {
                From = new MailAddress(cfg.FromEmail, string.IsNullOrWhiteSpace(cfg.FromName) ? "EdgeGateway" : cfg.FromName),
                Subject = subject,
                Body = htmlBody,
                IsBodyHtml = true,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8,
            };

            foreach (var recipient in recipients)
            {
                message.To.Add(recipient);
            }

            await client.SendMailAsync(message);

            return new SmtpSendResult
            {
                Success = true,
                Message = $"{recipients.Count} alıcıya gönderildi.",
                RecipientCount = recipients.Count,
                ElapsedMs = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds,
            };
        }
        catch (SmtpException ex)
        {
            return new SmtpSendResult
            {
                Success = false,
                Message = $"SMTP hatası ({ex.StatusCode}): {ex.Message}",
                ElapsedMs = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds,
            };
        }
        catch (Exception ex)
        {
            return new SmtpSendResult
            {
                Success = false,
                Message = ex.Message,
                ElapsedMs = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds,
            };
        }
    }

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
                    ssl: {(cfg.UseSsl ? "açık" : "kapalı")}<br/>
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
