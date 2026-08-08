// =====================================================
// EdgeGateway — Protocol Adapters: Provisioning & Diagnostics
//
// Two tabs:
//   1) Connection Setup & Provisioning — per-protocol config cards with a real
//      TCP "Test Connection" probe and a "Save & Apply" that persists to
//      /data/config.json and reconnects the running adapters in place.
//   2) Runtime Health & Diagnostics — live adapter metrics (state, throughput,
//      error rate, active tags, last read) with a per-adapter "Force Reconnect".
// =====================================================

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  getRuntimeConfig,
  updateRuntimeConfig,
  getGatewayStatus,
} from "@/api/client";
import {
  testAdapterConnection,
  applyAdapterConfig,
  reconnectAdapter,
  type AdapterTestRequest,
} from "@/api/adapters";
import type { RuntimeConfig, AdapterStatus } from "@/api/types";
import { useToast } from "@/toast/ToastContext";
import {
  Cable,
  Loader2,
  Save,
  RefreshCw,
  Radio,
  Cpu,
  Network,
  Plug,
  Activity,
  SlidersHorizontal,
  Gauge,
} from "lucide-react";

const SECURITY_POLICIES = [
  "None",
  "Basic256Sha256",
  "Aes128Sha256RsaOaep",
  "Aes256Sha256RsaPss",
];
const AUTH_MODES = ["Anonymous", "User", "Certificate"];

type TabKey = "setup" | "health";

// opc.tcp://host:port/path → { host, port }
function parseOpcUaHostPort(endpoint: string): { host: string; port: number } | null {
  const withPort = endpoint.match(/^opc\.tcp:\/\/([^:/]+):(\d+)/i);
  if (withPort) return { host: withPort[1], port: Number(withPort[2]) };
  const hostOnly = endpoint.match(/^opc\.tcp:\/\/([^:/]+)/i);
  if (hostOnly) return { host: hostOnly[1], port: 4840 };
  return null;
}

export default function AdaptersPage() {
  const { addToast } = useToast();
  const [tab, setTab] = useState<TabKey>("setup");

  const [config, setConfig] = useState<RuntimeConfig | null>(null);
  const [draft, setDraft] = useState<RuntimeConfig | null>(null);
  const [adapters, setAdapters] = useState<AdapterStatus[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState<string | null>(null);
  const [reconnecting, setReconnecting] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [cfg, status] = await Promise.all([
        getRuntimeConfig(),
        getGatewayStatus(),
      ]);
      setConfig(cfg);
      setDraft(cfg);
      setAdapters(status.adapterHealths ?? []);
    } catch (e) {
      addToast(
        "error",
        "Failed to load adapters",
        e instanceof Error ? e.message : "Unknown error",
      );
    } finally {
      setLoading(false);
    }
  }, [addToast]);

  useEffect(() => {
    load();
  }, [load]);

  // Keep the health table live without disturbing the setup form.
  useEffect(() => {
    const iv = setInterval(async () => {
      try {
        const status = await getGatewayStatus();
        setAdapters(status.adapterHealths ?? []);
      } catch {
        // transient polling errors are non-critical
      }
    }, 5000);
    return () => clearInterval(iv);
  }, []);

  const set = <K extends keyof RuntimeConfig>(k: K, v: RuntimeConfig[K]) =>
    setDraft((d) => (d ? { ...d, [k]: v } : d));

  const dirty =
    !!config && !!draft && JSON.stringify(config) !== JSON.stringify(draft);

  // ---- Test Connection (per card) ----
  const runTest = useCallback(
    async (key: string, payload: AdapterTestRequest) => {
      if (!payload.host?.trim()) {
        addToast("warning", "Host required", "Enter a host/IP before testing.");
        return;
      }
      setTesting(key);
      try {
        const res = await testAdapterConnection(payload);
        if (res.success) {
          addToast("success", "Connection OK", res.message);
        } else {
          addToast("error", "Connection failed", res.message);
        }
      } catch (e) {
        addToast(
          "error",
          "Probe error",
          e instanceof Error ? e.message : "Request failed",
        );
      } finally {
        setTesting(null);
      }
    },
    [addToast],
  );

  // ---- Save & Apply (persist + reconnect running adapters) ----
  const saveAndApply = useCallback(async () => {
    if (!draft) return;
    if ((draft.modbusPort ?? 0) < 1 || (draft.modbusPort ?? 0) > 65535) {
      addToast("warning", "Invalid Modbus port", "Port must be 1–65535.");
      return;
    }
    if ((draft.mqttPort ?? 0) < 1 || (draft.mqttPort ?? 0) > 65535) {
      addToast("warning", "Invalid MQTT port", "Port must be 1–65535.");
      return;
    }
    setSaving(true);
    try {
      const saved = await updateRuntimeConfig(draft);
      setConfig(saved);
      setDraft(saved);
      const applied = await applyAdapterConfig();
      addToast(
        "success",
        "Saved & applied",
        applied.message ||
          "Configuration persisted and running adapters reconnected.",
      );
      // Refresh health so the reconnect result is visible.
      const status = await getGatewayStatus();
      setAdapters(status.adapterHealths ?? []);
    } catch (e) {
      addToast(
        "error",
        "Save failed",
        e instanceof Error ? e.message : "Unknown error",
      );
    } finally {
      setSaving(false);
    }
  }, [draft, addToast]);

  // ---- Force Reconnect (per adapter) ----
  const forceReconnect = useCallback(
    async (instance: string) => {
      setReconnecting(instance);
      try {
        const res = await reconnectAdapter(instance);
        addToast(
          "success",
          "Reconnect triggered",
          `${res.instance} → ${res.health}`,
        );
        const status = await getGatewayStatus();
        setAdapters(status.adapterHealths ?? []);
      } catch (e) {
        addToast(
          "error",
          "Reconnect failed",
          e instanceof Error ? e.message : "Unknown error",
        );
      } finally {
        setReconnecting(null);
      }
    },
    [addToast],
  );

  if (loading) {
    return (
      <div className="flex items-center justify-center h-40 text-gray-500 gap-2">
        <Loader2 size={16} className="animate-spin" /> Loading adapters...
      </div>
    );
  }

  return (
    <div className="space-y-4">
      {/* Header */}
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

      {/* Tabs */}
      <div className="flex gap-1 border-b border-gray-800">
        {(
          [
            ["setup", "Connection Setup & Provisioning", SlidersHorizontal],
            ["health", "Runtime Health & Diagnostics", Activity],
          ] as const
        ).map(([key, label, Icon]) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            className={`flex items-center gap-1.5 px-4 py-2 text-xs font-medium border-b-2 -mb-px transition-colors ${
              tab === key
                ? "border-industrial-500 text-white"
                : "border-transparent text-gray-500 hover:text-gray-300"
            }`}
          >
            <Icon size={14} /> {label}
          </button>
        ))}
      </div>

      {tab === "setup" && draft && (
        <SetupTab
          draft={draft}
          set={set}
          testing={testing}
          saving={saving}
          dirty={dirty}
          onTest={runTest}
          onSaveApply={saveAndApply}
          onReset={() => setDraft(config)}
        />
      )}

      {tab === "health" && (
        <HealthTab
          adapters={adapters}
          reconnecting={reconnecting}
          onReconnect={forceReconnect}
        />
      )}
    </div>
  );
}

// ─────────────────────────────────────────── Tab 1: Setup

function SetupTab({
  draft,
  set,
  testing,
  saving,
  dirty,
  onTest,
  onSaveApply,
  onReset,
}: {
  draft: RuntimeConfig;
  set: <K extends keyof RuntimeConfig>(k: K, v: RuntimeConfig[K]) => void;
  testing: string | null;
  saving: boolean;
  dirty: boolean;
  onTest: (key: string, payload: AdapterTestRequest) => void;
  onSaveApply: () => void;
  onReset: () => void;
}) {
  const opcHostPort = parseOpcUaHostPort(draft.opcUaEndpoint ?? "");

  return (
    <div className="space-y-4">
      <div className="grid grid-cols-1 xl:grid-cols-3 gap-4">
        {/* OPC UA */}
        <AdapterCard icon={Radio} title="OPC UA" subtitle="opcua-primary">
          <Field
            label="Endpoint URL"
            mono
            value={draft.opcUaEndpoint ?? ""}
            onChange={(v) => set("opcUaEndpoint", v)}
            placeholder="opc.tcp://opc-plc:50000"
          />
          <SelectField
            label="Security Policy"
            value={draft.opcUaSecurityPolicy ?? "None"}
            options={SECURITY_POLICIES}
            onChange={(v) => set("opcUaSecurityPolicy", v)}
          />
          <SelectField
            label="Authentication Mode"
            value={draft.opcUaAuthMode ?? "Anonymous"}
            options={AUTH_MODES}
            onChange={(v) => set("opcUaAuthMode", v)}
          />
          <TestButton
            testing={testing === "opcua"}
            disabled={!opcHostPort}
            hint={
              opcHostPort
                ? `Probes ${opcHostPort.host}:${opcHostPort.port}`
                : "Enter a valid opc.tcp:// endpoint"
            }
            onClick={() =>
              opcHostPort &&
              onTest("opcua", {
                protocol: "opcua",
                host: opcHostPort.host,
                port: opcHostPort.port,
              })
            }
          />
        </AdapterCard>

        {/* Modbus TCP */}
        <AdapterCard icon={Cpu} title="Modbus TCP" subtitle="modbus-primary">
          <Field
            label="Host / IP"
            mono
            value={draft.modbusHost ?? ""}
            onChange={(v) => set("modbusHost", v)}
            placeholder="modbus-sim"
          />
          <div className="grid grid-cols-2 gap-3">
            <NumberField
              label="Port"
              value={draft.modbusPort ?? 502}
              onChange={(v) => set("modbusPort", v)}
            />
            <NumberField
              label="Slave / Unit ID"
              value={draft.modbusUnitId ?? 1}
              onChange={(v) => set("modbusUnitId", v)}
            />
          </div>
          <NumberField
            label="Polling Interval (ms)"
            value={draft.modbusPollIntervalMs ?? 1000}
            onChange={(v) => set("modbusPollIntervalMs", v)}
          />
          <TestButton
            testing={testing === "modbus"}
            disabled={!draft.modbusHost}
            hint={`Probes ${draft.modbusHost ?? "?"}:${draft.modbusPort ?? 502}`}
            onClick={() =>
              onTest("modbus", {
                protocol: "modbus",
                host: draft.modbusHost ?? "",
                port: draft.modbusPort ?? 502,
              })
            }
          />
        </AdapterCard>

        {/* MQTT Broker */}
        <AdapterCard icon={Network} title="MQTT Broker" subtitle="mqtt-primary">
          <div className="grid grid-cols-2 gap-3">
            <Field
              label="Host / IP"
              mono
              value={draft.mqttHost ?? ""}
              onChange={(v) => set("mqttHost", v)}
              placeholder="mosquitto"
            />
            <NumberField
              label="Port"
              value={draft.mqttPort ?? 1883}
              onChange={(v) => set("mqttPort", v)}
            />
          </div>
          <Field
            label="Topic Filter"
            mono
            value={draft.mqttTopic ?? ""}
            onChange={(v) => set("mqttTopic", v)}
            placeholder="sensors/#"
          />
          <Field
            label="Client ID"
            value={draft.mqttClientId ?? ""}
            onChange={(v) => set("mqttClientId", v)}
            placeholder="(auto-generated if blank)"
          />
          <div className="grid grid-cols-2 gap-3">
            <Field
              label="Username"
              value={draft.mqttUsername ?? ""}
              onChange={(v) => set("mqttUsername", v)}
              placeholder="(optional)"
            />
            <Field
              label="Password"
              type="password"
              value={draft.mqttPassword ?? ""}
              onChange={(v) => set("mqttPassword", v)}
              placeholder="(optional)"
            />
          </div>
          <TestButton
            testing={testing === "mqtt"}
            disabled={!draft.mqttHost}
            hint={`Probes ${draft.mqttHost ?? "?"}:${draft.mqttPort ?? 1883}`}
            onClick={() =>
              onTest("mqtt", {
                protocol: "mqtt",
                host: draft.mqttHost ?? "",
                port: draft.mqttPort ?? 1883,
              })
            }
          />
        </AdapterCard>
      </div>

      {/* Global ingestion + Save & Apply */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg">
        <div className="px-4 py-3 border-b border-gray-800 flex items-center gap-2">
          <Gauge size={15} className="text-gray-500" />
          <h3 className="text-sm font-semibold text-white">
            Global Ingestion & Apply
          </h3>
        </div>
        <div className="p-4 flex items-end justify-between flex-wrap gap-4">
          <div className="max-w-xs">
            <NumberField
              label="Deadband (absolute)"
              value={draft.deadband}
              step="0.1"
              onChange={(v) => set("deadband", v)}
            />
            <p className="text-[11px] text-gray-600 mt-1">
              Applied live to the ingestion filter across all adapters.
            </p>
          </div>
          <div className="flex items-center gap-2">
            <label className="flex items-center gap-2 text-sm text-gray-300 mr-2">
              <input
                type="checkbox"
                checked={draft.modbusEnabled ?? true}
                onChange={(e) => set("modbusEnabled", e.target.checked)}
                className="rounded bg-gray-800 border-gray-600"
              />
              Modbus enabled
            </label>
            <button
              onClick={onReset}
              disabled={!dirty || saving}
              className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 disabled:opacity-40"
            >
              Reset
            </button>
            <button
              onClick={onSaveApply}
              disabled={saving}
              className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
            >
              {saving ? (
                <Loader2 size={13} className="animate-spin" />
              ) : (
                <Save size={13} />
              )}
              Save &amp; Apply
            </button>
          </div>
        </div>
        <div className="px-4 pb-3 -mt-1">
          <p className="text-[11px] text-gray-600">
            Save &amp; Apply persists to <code>/data/config.json</code> and
            reconnects the running adapters in place — no gateway restart, active
            sessions stay up.
          </p>
        </div>
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── Tab 2: Health

const HEALTH_META: Record<
  string,
  { label: string; cls: string; dot: string }
> = {
  Healthy: {
    label: "Healthy",
    cls: "text-green-400 border-green-800 bg-green-900/30",
    dot: "bg-green-400",
  },
  Degraded: {
    label: "Reconnecting",
    cls: "text-amber-400 border-amber-800 bg-amber-900/30",
    dot: "bg-amber-400",
  },
  Faulted: {
    label: "Faulted",
    cls: "text-red-400 border-red-800 bg-red-900/30",
    dot: "bg-red-400",
  },
  Stopped: {
    label: "Stopped",
    cls: "text-gray-400 border-gray-700 bg-gray-800/60",
    dot: "bg-gray-500",
  },
};

function HealthBadge({ health }: { health: string }) {
  const m = HEALTH_META[health] ?? HEALTH_META.Stopped;
  return (
    <span
      className={`inline-flex items-center gap-1.5 px-2 py-0.5 rounded-full text-xs font-medium border ${m.cls}`}
    >
      <span className={`w-1.5 h-1.5 rounded-full ${m.dot}`} />
      {m.label}
    </span>
  );
}

function HealthTab({
  adapters,
  reconnecting,
  onReconnect,
}: {
  adapters: AdapterStatus[];
  reconnecting: string | null;
  onReconnect: (instance: string) => void;
}) {
  const totals = useMemo(() => {
    const ok = adapters.reduce((s, a) => s + a.successfulReadCount, 0);
    const fail = adapters.reduce((s, a) => s + a.failedReadCount, 0);
    const healthy = adapters.filter((a) => a.health === "Healthy").length;
    return { ok, fail, healthy, count: adapters.length };
  }, [adapters]);

  return (
    <div className="space-y-4">
      {/* Summary tiles */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
        <StatTile label="Adapters" value={String(totals.count)} icon={Plug} />
        <StatTile
          label="Healthy"
          value={`${totals.healthy}/${totals.count}`}
          icon={Activity}
          accent="text-green-400"
        />
        <StatTile
          label="Total Reads OK"
          value={totals.ok.toLocaleString()}
          icon={Gauge}
        />
        <StatTile
          label="Failed Reads"
          value={totals.fail.toLocaleString()}
          icon={RefreshCw}
          accent={totals.fail > 0 ? "text-amber-400" : "text-gray-300"}
        />
      </div>

      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white">
            Live Adapter Diagnostics
          </h3>
          <p className="text-xs text-gray-500 mt-0.5">
            Real-time metrics from the adapter hosted service (refreshes every
            5s).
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
                  <th className="px-4 py-2 font-medium">State</th>
                  <th className="px-4 py-2 font-medium text-right">Reads OK</th>
                  <th className="px-4 py-2 font-medium text-right">Failed</th>
                  <th className="px-4 py-2 font-medium text-right">Error Rate</th>
                  <th className="px-4 py-2 font-medium text-right">Tags</th>
                  <th className="px-4 py-2 font-medium">Last Read</th>
                  <th className="px-4 py-2 font-medium text-right">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {adapters.map((a) => {
                  const total = a.successfulReadCount + a.failedReadCount;
                  const errRate =
                    total > 0 ? (a.failedReadCount / total) * 100 : 0;
                  return (
                    <tr key={a.instanceName} className="hover:bg-gray-800/40">
                      <td className="px-4 py-2 text-white font-mono text-xs">
                        {a.instanceName}
                      </td>
                      <td className="px-4 py-2 text-gray-400">
                        {a.adapterType}
                      </td>
                      <td className="px-4 py-2">
                        <HealthBadge health={a.health} />
                      </td>
                      <td className="px-4 py-2 text-right text-gray-300 tabular-nums">
                        {a.successfulReadCount.toLocaleString()}
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums">
                        <span
                          className={
                            a.failedReadCount > 0
                              ? "text-amber-400"
                              : "text-gray-500"
                          }
                        >
                          {a.failedReadCount.toLocaleString()}
                        </span>
                      </td>
                      <td className="px-4 py-2 text-right tabular-nums">
                        <span
                          className={
                            errRate >= 25
                              ? "text-red-400"
                              : errRate > 0
                                ? "text-amber-400"
                                : "text-gray-500"
                          }
                        >
                          {errRate.toFixed(1)}%
                        </span>
                      </td>
                      <td className="px-4 py-2 text-right text-gray-400 tabular-nums">
                        {a.subscribedTags}
                      </td>
                      <td className="px-4 py-2 text-gray-500 text-xs font-mono">
                        {a.lastSuccessfulRead
                          ? new Date(a.lastSuccessfulRead).toLocaleTimeString()
                          : "—"}
                      </td>
                      <td className="px-4 py-2 text-right">
                        <button
                          onClick={() => onReconnect(a.instanceName)}
                          disabled={reconnecting === a.instanceName}
                          className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded text-xs bg-gray-800 text-gray-200 hover:bg-industrial-600/30 hover:text-industrial-200 border border-gray-700 disabled:opacity-50"
                          title="Force reconnect / restart this adapter"
                        >
                          {reconnecting === a.instanceName ? (
                            <Loader2 size={12} className="animate-spin" />
                          ) : (
                            <RefreshCw size={12} />
                          )}
                          Force Reconnect
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── primitives

function AdapterCard({
  icon: Icon,
  title,
  subtitle,
  children,
}: {
  icon: typeof Radio;
  title: string;
  subtitle: string;
  children: React.ReactNode;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg flex flex-col">
      <div className="px-4 py-3 border-b border-gray-800 flex items-center gap-2.5">
        <div className="p-1.5 rounded bg-industrial-600/20 text-industrial-300">
          <Icon size={16} />
        </div>
        <div>
          <h3 className="text-sm font-semibold text-white leading-tight">
            {title}
          </h3>
          <p className="text-[11px] text-gray-500 font-mono">{subtitle}</p>
        </div>
      </div>
      <div className="p-4 space-y-3 flex-1">{children}</div>
    </div>
  );
}

function TestButton({
  testing,
  disabled,
  hint,
  onClick,
}: {
  testing: boolean;
  disabled?: boolean;
  hint?: string;
  onClick: () => void;
}) {
  return (
    <div className="pt-1">
      <button
        onClick={onClick}
        disabled={testing || disabled}
        className="w-full flex items-center justify-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-200 hover:bg-industrial-600/30 border border-industrial-700 disabled:opacity-40"
      >
        {testing ? (
          <Loader2 size={13} className="animate-spin" />
        ) : (
          <Plug size={13} />
        )}
        Test Connection
      </button>
      {hint && (
        <p className="text-[11px] text-gray-600 mt-1 text-center">{hint}</p>
      )}
    </div>
  );
}

function StatTile({
  label,
  value,
  icon: Icon,
  accent = "text-gray-100",
}: {
  label: string;
  value: string;
  icon: typeof Plug;
  accent?: string;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-3 flex items-center gap-3">
      <div className="p-2 rounded bg-gray-800 text-gray-400">
        <Icon size={16} />
      </div>
      <div>
        <div className="text-[10px] uppercase tracking-wider text-gray-500">
          {label}
        </div>
        <div className={`text-lg font-semibold tabular-nums ${accent}`}>
          {value}
        </div>
      </div>
    </div>
  );
}

function Field({
  label,
  value,
  onChange,
  placeholder,
  type = "text",
  mono,
}: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  placeholder?: string;
  type?: string;
  mono?: boolean;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <input
        type={type}
        value={value}
        placeholder={placeholder}
        onChange={(e) => onChange(e.target.value)}
        className={`mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600 ${
          mono ? "font-mono text-xs" : ""
        }`}
      />
    </label>
  );
}

function NumberField({
  label,
  value,
  onChange,
  step,
}: {
  label: string;
  value: number;
  onChange: (v: number) => void;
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
    </label>
  );
}

function SelectField({
  label,
  value,
  options,
  onChange,
}: {
  label: string;
  value: string;
  options: string[];
  onChange: (v: string) => void;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <select
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
      >
        {options.map((o) => (
          <option key={o} value={o}>
            {o}
          </option>
        ))}
      </select>
    </label>
  );
}
