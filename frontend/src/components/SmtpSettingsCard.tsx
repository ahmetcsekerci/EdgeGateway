// =====================================================
// EdgeGateway — SMTP yapılandırma kartı (Settings sayfası)
//
// Parola tek yönlüdür: sunucuya gider, geri gelmez. Kayıtlı bir parola
// varsa alan boş görünür ve boş bırakılırsa mevcut parola korunur.
// =====================================================

import { useCallback, useEffect, useState } from "react";
import {
  Mail, Send, Loader2, CheckCircle2, AlertTriangle, ShieldCheck,
} from "lucide-react";
import {
  getSmtpSettings, saveSmtpSettings, testSmtp,
  type SmtpSendResult, type SmtpSettingsDto,
} from "@/api/scada";

const EMPTY: SmtpSettingsDto = {
  host: "",
  port: 587,
  useSsl: true,
  username: "",
  password: "",
  fromEmail: "",
  fromName: "EdgeGateway",
  recipients: "",
  enabled: false,
  hasPassword: false,
};

export default function SmtpSettingsCard() {
  const [form, setForm] = useState<SmtpSettingsDto>(EMPTY);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);
  const [testResult, setTestResult] = useState<SmtpSendResult | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const s = await getSmtpSettings();
      setForm({ ...s, password: "" });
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

  const save = async () => {
    setSaving(true);
    setError(null);
    setTestResult(null);
    try {
      const s = await saveSmtpSettings(form);
      setForm({ ...s, password: "" });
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

            <label className="flex items-end gap-2 text-sm pb-1.5">
              <input type="checkbox" checked={form.useSsl}
                onChange={(e) => patch({ useSsl: e.target.checked })}
                className="rounded bg-gray-800 border-gray-600 accent-industrial-500" />
              <span className="text-gray-300">Use SSL/TLS</span>
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Username</span>
              <input className={`${input} mt-1`} value={form.username}
                onChange={(e) => patch({ username: e.target.value })} />
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">
                Password{" "}
                {form.hasPassword && (
                  <span className="text-green-500">· saved (leave blank to keep)</span>
                )}
              </span>
              <input type="password" className={`${input} mt-1`} value={form.password ?? ""}
                placeholder={form.hasPassword ? "••••••••" : ""}
                onChange={(e) => patch({ password: e.target.value })} />
            </label>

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
            <p className="text-[11px] text-gray-500 flex items-center gap-1.5 max-w-sm">
              <ShieldCheck size={12} className="shrink-0" />
              Parola AES-GCM ile şifrelenerek saklanır ve API yanıtlarında geri döndürülmez.
            </p>
            <div className="flex gap-2">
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
