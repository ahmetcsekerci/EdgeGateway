// =====================================================
// EdgeGateway — Protocol Adapters & Runtime Configuration
//
// Adaptörler ağ geçidi içinde kod ile kaydedilir (OPC UA + MQTT) ve
// /api/monitoring/status üzerinden canlı sağlık durumu raporlanır.
// Bu sayfa o durumu gösterir ve backend'in GERÇEKTEN desteklediği
// çalışma zamanı ayarlarını (/api/config) düzenler.
// =====================================================

import { useEffect, useState, useCallback } from "react";
import {
  getRuntimeConfig,
  updateRuntimeConfig,
  getGatewayStatus,
} from "@/api/client";
import type { RuntimeConfig, AdapterStatus } from "@/api/types";
import {
  Cable,
  Loader2,
  X,
  Save,
  RefreshCw,
  CheckCircle2,
  AlertTriangle,
} from "lucide-react";

const healthColor: Record<string, string> = {
  Healthy: "text-green-400 border-green-800 bg-green-900/30",
  Degraded: "text-yellow-400 border-yellow-800 bg-yellow-900/30",
  Faulted: "text-red-400 border-red-800 bg-red-900/30",
  Stopped: "text-gray-500 border-gray-700 bg-gray-800/50",
};

export default function AdaptersPage() {
  const [config, setConfig] = useState<RuntimeConfig | null>(null);
  const [draft, setDraft] = useState<RuntimeConfig | null>(null);
  const [adapters, setAdapters] = useState<AdapterStatus[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [savedAt, setSavedAt] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [cfg, status] = await Promise.all([
        getRuntimeConfig(),
        getGatewayStatus(),
      ]);
      setConfig(cfg);
      setDraft(cfg);
      setAdapters(status.adapterHealths ?? []);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Failed to load configuration");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  // Adaptör sağlığını canlı tut (yapılandırma formunu bozmadan).
  useEffect(() => {
    const iv = setInterval(async () => {
      try {
        const status = await getGatewayStatus();
        setAdapters(status.adapterHealths ?? []);
      } catch {
        // Yoklama hatası kritik değil.
      }
    }, 5000);
    return () => clearInterval(iv);
  }, []);

  const handleSave = async () => {
    if (!draft) return;

    if (draft.mqttPort < 1 || draft.mqttPort > 65535) {
      setError("MQTT port must be between 1 and 65535.");
      return;
    }
    if (!/^\d{1,2}:\d{2}:\d{2}$/.test(draft.purgeCheckInterval)) {
      setError("Purge check interval must look like 00:10:00 (hh:mm:ss).");
      return;
    }
    if (draft.purgeMaxAgeDays <= 0) {
      setError("Retention days must be greater than zero.");
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const saved = await updateRuntimeConfig(draft);
      setConfig(saved);
      setDraft(saved);
      setSavedAt(new Date().toLocaleTimeString());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Save failed");
    } finally {
      setSaving(false);
    }
  };

  const dirty =
    !!config && !!draft && JSON.stringify(config) !== JSON.stringify(draft);

  if (loading) {
    return (
      <div className="flex items-center justify-center h-40 text-gray-500 gap-2">
        <Loader2 size={16} className="animate-spin" /> Loading adapters...
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Cable size={20} className="text-industrial-500" />
          Protocol Adapters
        </h2>
        <button
          onClick={load}
          className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
        >
          <RefreshCw size={14} /> Refresh
        </button>
      </div>

      {error && (
        <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
          <span className="flex items-center gap-2">
            <AlertTriangle size={14} />
            {error}
          </span>
          <button onClick={() => setError(null)} className="hover:text-white">
            <X size={14} />
          </button>
        </div>
      )}

      {/* ---------- Live adapter health ---------- */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white">
            Registered Adapters
          </h3>
          <p className="text-xs text-gray-500 mt-0.5">
            Adapters are provisioned by the gateway at startup. Assign tags to
            them from the Tags page (Protocol / Adapter Instance).
          </p>
        </div>

        {adapters.length === 0 ? (
          <div className="px-4 py-8 text-center text-gray-500 text-sm">
            No adapters registered.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-gray-950 text-gray-400 text-left">
                <tr>
                  <th className="px-4 py-2 font-medium">Instance</th>
                  <th className="px-4 py-2 font-medium">Type</th>
                  <th className="px-4 py-2 font-medium">Health</th>
                  <th className="px-4 py-2 font-medium">Tags</th>
                  <th className="px-4 py-2 font-medium">Last Read</th>
                  <th className="px-4 py-2 font-medium">Reads (OK/Fail)</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {adapters.map((a) => (
                  <tr key={a.instanceName} className="hover:bg-gray-800/40">
                    <td className="px-4 py-2 text-white font-mono text-xs">
                      {a.instanceName}
                    </td>
                    <td className="px-4 py-2 text-gray-400">{a.adapterType}</td>
                    <td className="px-4 py-2">
                      <span
                        className={`inline-block px-2 py-0.5 rounded-full text-xs font-medium border ${
                          healthColor[a.health] ?? healthColor.Stopped
                        }`}
                      >
                        {a.health}
                      </span>
                    </td>
                    <td className="px-4 py-2 text-gray-400">
                      {a.subscribedTags}
                    </td>
                    <td className="px-4 py-2 text-gray-500 text-xs font-mono">
                      {a.lastSuccessfulRead
                        ? new Date(a.lastSuccessfulRead).toLocaleTimeString()
                        : "—"}
                    </td>
                    <td className="px-4 py-2 text-gray-400">
                      {a.successfulReadCount} / {a.failedReadCount}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* ---------- Runtime configuration ---------- */}
      {draft && (
        <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
          <div className="px-4 py-3 border-b border-gray-800 flex items-center justify-between">
            <h3 className="text-sm font-semibold text-white">
              Runtime Configuration
            </h3>
            {savedAt && !dirty && (
              <span className="flex items-center gap-1 text-xs text-green-400">
                <CheckCircle2 size={12} /> Saved at {savedAt}
              </span>
            )}
          </div>

          <div className="p-4 grid grid-cols-1 sm:grid-cols-2 gap-4">
            <NumberField
              label="Deadband (absolute)"
              value={draft.deadband}
              step="0.1"
              onChange={(v) => setDraft({ ...draft, deadband: v })}
              hint="Values changing less than this are discarded."
            />
            <TextField
              label="MQTT Host"
              value={draft.mqttHost}
              onChange={(v) => setDraft({ ...draft, mqttHost: v })}
            />
            <NumberField
              label="MQTT Port"
              value={draft.mqttPort}
              onChange={(v) => setDraft({ ...draft, mqttPort: v })}
            />
            <TextField
              label="MQTT Topic"
              value={draft.mqttTopic}
              onChange={(v) => setDraft({ ...draft, mqttTopic: v })}
              hint="Wildcards supported, e.g. sensors/#"
            />
            <TextField
              label="Purge Check Interval"
              value={draft.purgeCheckInterval}
              onChange={(v) => setDraft({ ...draft, purgeCheckInterval: v })}
              hint="hh:mm:ss — production default 00:10:00"
            />
            <TextField
              label="Purge Disk Path"
              value={draft.purgeDiskPath}
              onChange={(v) => setDraft({ ...draft, purgeDiskPath: v })}
            />
            <NumberField
              label="Retention (days)"
              value={draft.purgeMaxAgeDays}
              onChange={(v) => setDraft({ ...draft, purgeMaxAgeDays: v })}
              hint="Sensor data older than this is purged."
            />
          </div>

          <div className="px-4 py-3 border-t border-gray-800 flex items-center justify-between gap-3 flex-wrap">
            <p className="text-xs text-gray-500 max-w-md">
              MQTT and purge changes are persisted to /data/config.json and
              applied on the next restart. Deadband applies immediately.
            </p>
            <div className="flex gap-2">
              <button
                onClick={() => setDraft(config)}
                disabled={!dirty || saving}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 disabled:opacity-40"
              >
                Reset
              </button>
              <button
                onClick={handleSave}
                disabled={!dirty || saving}
                className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-40"
              >
                {saving ? (
                  <Loader2 size={12} className="animate-spin" />
                ) : (
                  <Save size={12} />
                )}
                Save
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

// ------- form primitives -------
function TextField({
  label,
  value,
  onChange,
  hint,
}: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  hint?: string;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <input
        type="text"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
      />
      {hint && <span className="text-gray-600 text-[11px]">{hint}</span>}
    </label>
  );
}

function NumberField({
  label,
  value,
  onChange,
  hint,
  step,
}: {
  label: string;
  value: number;
  onChange: (v: number) => void;
  hint?: string;
  step?: string;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <input
        type="number"
        step={step}
        value={value}
        onChange={(e) => onChange(Number(e.target.value))}
        className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
      />
      {hint && <span className="text-gray-600 text-[11px]">{hint}</span>}
    </label>
  );
}
