// =====================================================
// EdgeGateway — SMTP yapılandırma kartı (Settings sayfası)
//
// MailKit tabanlı esnek şifreleme motoru (STARTTLS / Implicit SSL /
// kimlik doğrulamasız relay / kendinden imzalı sertifika) için tam kontrol.
// Parola tek yönlüdür: sunucuya gider, geri gelmez. Kayıtlı bir parola
// varsa alan boş görünür ve boş bırakılırsa mevcut parola korunur.
// =====================================================

import { useCallback, useEffect, useState } from "react";
import {
  Mail, Send, Loader2, CheckCircle2, AlertTriangle, ShieldCheck,
  ShieldAlert, Lock, Info, Eye, EyeOff,
} from "lucide-react";
import {
  getSmtpSettings, saveSmtpSettings, testSmtp,
  type SmtpEncryptionMode, type SmtpSendResult, type SmtpSettingsDto,
} from "@/api/scada";

const EMPTY: SmtpSettingsDto = {
  host: "",
  port: 587,
  useSsl: true,
  encryptionMode: "Auto",
  allowSelfSignedCerts: false,
  requireAuth: true,
  timeoutSeconds: 10,
  username: "",
  password: "",
  fromEmail: "",
  fromName: "EdgeGateway",
  recipients: "",
  enabled: false,
  hasPassword: false,
  testRecipientEmail: "",
};

// Şifreleme modu → kanonik varsayılan port (mod değişince otomatik önerilir).
const MODE_PORT: Record<SmtpEncryptionMode, number> = {
  Auto: 587,
  StartTls: 587,
  StartTlsWhenAvailable: 587,
  SslOnConnect: 465,
  None: 25,
};

const ENCRYPTION_OPTIONS: { value: SmtpEncryptionMode; label: string }[] = [
  { value: "Auto", label: "Auto (Recommended)" },
  { value: "StartTls", label: "STARTTLS (Port 587 / 25)" },
  { value: "SslOnConnect", label: "Implicit SSL/TLS (Port 465)" },
  { value: "None", label: "None / Unencrypted (Port 25)" },
];

export default function SmtpSettingsCard() {
  const [form, setForm] = useState<SmtpSettingsDto>(EMPTY);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const [testResult, setTestResult] = useState<SmtpSendResult | null>(null);
  const [showPassword, setShowPassword] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const s = await getSmtpSettings();
      setForm({ ...s, password: "", testRecipientEmail: "" });
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "SMTP ayarları yüklenemedi");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const patch = (changes: Partial<SmtpSettingsDto>) =>
    setForm((prev) => ({ ...prev, ...changes }));

  // Mod değişince, port hâlâ bilinen bir varsayılandaysa uygun porta geç.
  const changeMode = (mode: SmtpEncryptionMode) => {
    const known = new Set([0, 25, 465, 587, 2525]);
    patch({
      encryptionMode: mode,
      ...(known.has(form.port) ? { port: MODE_PORT[mode] } : {}),
    });
  };

  const save = async () => {
    setSaving(true);
    setError(null);
    setTestResult(null);
    try {
      const s = await saveSmtpSettings(form);
      setForm({ ...s, password: "", testRecipientEmail: form.testRecipientEmail });
      setSaved(new Date().toLocaleTimeString());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Kaydedilemedi");
    } finally {
      setSaving(false);
    }
  };

  const runTest = async () => {
    setTesting(true);
    setTestResult(null);
    setError(null);
    try {
      // Kaydetmeden mevcut form değerleriyle dene.
      setTestResult(await testSmtp(form));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Test isteği başarısız");
    } finally {
      setTesting(false);
    }
  };

  const input =
    "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600";

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
      <div className="px-4 py-3 border-b border-gray-800 flex items-center justify-between">
        <h3 className="text-sm font-semibold text-white flex items-center gap-2">
          <Mail size={16} className="text-industrial-500" />
          SMTP Notifications
        </h3>
        {saved && (
          <span className="text-xs text-green-400 flex items-center gap-1">
            <CheckCircle2 size={12} /> {saved}
          </span>
        )}
      </div>

      {loading ? (
        <div className="px-4 py-8 text-center text-gray-500 flex items-center justify-center gap-2">
          <Loader2 size={16} className="animate-spin" /> Loading…
        </div>
      ) : (
        <>
          {/* Sağlayıcı ipuçları */}
          <div className="mx-4 mt-4 px-3 py-2 rounded bg-blue-950/40 border border-blue-900/60 text-[11px] text-blue-200/90 flex items-start gap-2">
            <Info size={13} className="mt-0.5 shrink-0" />
            <div className="leading-relaxed">
              <b>Gmail:</b> 2FA açıksa normal parola çalışmaz — {" "}
              <span className="font-mono">myaccount.google.com/apppasswords</span>{" "}
              adresinden bir <b>Uygulama Parolası</b> oluşturun ve STARTTLS (587) kullanın.
              {" "}<b>Office 365:</b> <span className="font-mono">smtp.office365.com:587</span> · STARTTLS.
              {" "}<b>Dahili relay:</b> Port 25 · <i>None</i> · “Require Authentication” kapalı.
            </div>
          </div>

          <div className="p-4 grid grid-cols-1 sm:grid-cols-2 gap-3">
            <label className="block text-sm sm:col-span-2">
              <span className="text-gray-400 text-xs">SMTP host</span>
              <input className={`${input} mt-1`} value={form.host} placeholder="smtp.gmail.com"
                onChange={(e) => patch({ host: e.target.value })} />
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Port</span>
              <input type="number" className={`${input} mt-1`} value={form.port}
                onChange={(e) => patch({ port: Number(e.target.value) || 0 })} />
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs flex items-center gap-1">
                <Lock size={11} /> Encryption mode
              </span>
              <select className={`${input} mt-1`} value={form.encryptionMode}
                onChange={(e) => changeMode(e.target.value as SmtpEncryptionMode)}>
                {ENCRYPTION_OPTIONS.map((o) => (
                  <option key={o.value} value={o.value}>{o.label}</option>
                ))}
              </select>
            </label>

            {/* Kimlik doğrulama anahtarı */}
            <label className="flex items-center gap-2 text-sm sm:col-span-2 pt-1">
              <input type="checkbox" checked={form.requireAuth}
                onChange={(e) => patch({ requireAuth: e.target.checked })}
                className="rounded bg-gray-800 border-gray-600 accent-industrial-500" />
              <span className="text-gray-300">
                Require authentication{" "}
                <span className="text-gray-500 text-xs">
                  (kapatın: IP beyaz listeli / kimlik doğrulamasız relay)
                </span>
              </span>
            </label>

            {form.requireAuth && (
              <>
                <label className="block text-sm">
                  <span className="text-gray-400 text-xs">Username</span>
                  <input className={`${input} mt-1`} value={form.username}
                    autoComplete="off"
                    onChange={(e) => patch({ username: e.target.value })} />
                </label>

                <label className="block text-sm">
                  <span className="text-gray-400 text-xs">
                    Password{" "}
                    {form.hasPassword && (
                      <span className="text-green-500">· saved (leave blank to keep)</span>
                    )}
                  </span>
                  <div className="relative mt-1">
                    <input
                      type={showPassword ? "text" : "password"}
                      className={`${input} pr-9`}
                      value={form.password ?? ""}
                      autoComplete="new-password"
                      placeholder={form.hasPassword ? "••••••••" : "Gmail App Password (spaces OK)"}
                      onChange={(e) => patch({ password: e.target.value })}
                    />
                    <button
                      type="button"
                      tabIndex={-1}
                      onClick={() => setShowPassword((v) => !v)}
                      title={showPassword ? "Parolayı gizle" : "Parolayı göster"}
                      aria-label={showPassword ? "Hide password" : "Show password"}
                      className="absolute right-2 top-1/2 -translate-y-1/2 text-gray-500 hover:text-gray-300"
                    >
                      {showPassword ? <EyeOff size={14} /> : <Eye size={14} />}
                    </button>
                  </div>
                  <span className="text-[10px] text-gray-500">
                    Gmail App Password’ları boşluklu yapıştırabilirsiniz — Gmail’e
                    gönderilirken boşluklar otomatik temizlenir.
                  </span>
                </label>
              </>
            )}

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">From email</span>
              <input className={`${input} mt-1`} value={form.fromEmail} placeholder="alerts@plant.local"
                onChange={(e) => patch({ fromEmail: e.target.value })} />
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">From name</span>
              <input className={`${input} mt-1`} value={form.fromName}
                onChange={(e) => patch({ fromName: e.target.value })} />
            </label>

            <label className="block text-sm sm:col-span-2">
              <span className="text-gray-400 text-xs">
                Recipients (comma separated)
              </span>
              <input className={`${input} mt-1`} value={form.recipients}
                placeholder="ops@plant.local, maintenance@plant.local"
                onChange={(e) => patch({ recipients: e.target.value })} />
            </label>

            {/* Kendinden imzalı sertifika anahtarı + uyarı rozeti */}
            <div className="sm:col-span-2">
              <label className="flex items-center gap-2 text-sm">
                <input type="checkbox" checked={form.allowSelfSignedCerts}
                  onChange={(e) => patch({ allowSelfSignedCerts: e.target.checked })}
                  className="rounded bg-gray-800 border-gray-600 accent-amber-500" />
                <span className="text-gray-300">Allow self-signed / untrusted SSL certificates</span>
                {form.allowSelfSignedCerts && (
                  <span className="inline-flex items-center gap-1 px-1.5 py-0.5 rounded text-[10px] font-medium text-amber-300 bg-amber-900/40 border border-amber-800">
                    <ShieldAlert size={10} /> güvenlik düşürülür
                  </span>
                )}
              </label>
            </div>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Timeout (seconds)</span>
              <input type="number" min={1} max={120} className={`${input} mt-1`}
                value={form.timeoutSeconds}
                onChange={(e) => patch({ timeoutSeconds: Number(e.target.value) || 10 })} />
            </label>

            <label className="flex items-center gap-2 text-sm sm:col-span-2">
              <input type="checkbox" checked={form.enabled}
                onChange={(e) => patch({ enabled: e.target.checked })}
                className="rounded bg-gray-800 border-gray-600 accent-industrial-500" />
              <span className="text-gray-300">
                Enable email notifications for alarm rules with “Send email” checked
              </span>
            </label>
          </div>

          {error && (
            <div className="mx-4 mb-3 px-3 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-xs flex items-center gap-2">
              <AlertTriangle size={13} /> {error}
            </div>
          )}

          {testResult && (
            <div
              className={`mx-4 mb-3 px-3 py-2 rounded border text-xs flex items-start gap-2 ${
                testResult.success
                  ? "bg-green-900/30 border-green-800 text-green-300"
                  : "bg-red-900/40 border-red-800 text-red-300"
              }`}
            >
              {testResult.success ? <CheckCircle2 size={13} className="mt-0.5" /> : <AlertTriangle size={13} className="mt-0.5" />}
              <div>
                <div className="font-medium">
                  {testResult.success ? "Test mesajı gönderildi" : "Test başarısız"}
                </div>
                <div className="opacity-80 mt-0.5">{testResult.message}</div>
                {testResult.elapsedMs > 0 && (
                  <div className="opacity-60 mt-0.5">{testResult.elapsedMs} ms</div>
                )}
              </div>
            </div>
          )}

          <div className="px-4 py-3 border-t border-gray-800 flex items-center justify-between gap-3 flex-wrap">
            <p className="text-[11px] text-gray-500 flex items-center gap-1.5 max-w-xs">
              <ShieldCheck size={12} className="shrink-0" />
              Parola AES-GCM ile şifrelenerek saklanır ve API yanıtlarında geri döndürülmez.
            </p>
            <div className="flex items-end gap-2">
              <label className="block text-sm">
                <span className="text-gray-500 text-[10px]">Test recipient (optional)</span>
                <input className={`${input} mt-0.5 w-56`} value={form.testRecipientEmail ?? ""}
                  placeholder={form.recipients ? "defaults to recipients" : "you@example.com"}
                  onChange={(e) => patch({ testRecipientEmail: e.target.value })} />
              </label>
              <button onClick={runTest} disabled={testing || !form.host}
                className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-200 hover:bg-gray-700 disabled:opacity-40">
                {testing ? <Loader2 size={12} className="animate-spin" /> : <Send size={12} />}
                Send test
              </button>
              <button onClick={save} disabled={saving}
                className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50">
                {saving ? "Saving…" : "Save"}
              </button>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
