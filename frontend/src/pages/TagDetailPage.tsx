import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useParams, useNavigate } from "react-router-dom";
import {
  ArrowLeft,
  Loader2,
  Activity,
  Settings as SettingsIcon,
  Bell,
  Plus,
  Edit,
  Trash2,
  X,
  RefreshCw,
} from "lucide-react";
import {
  LineChart,
  Line,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  ResponsiveContainer,
  ReferenceLine,
} from "recharts";
import { getTag, updateTag } from "@/api/client";
import { listAdapters, type AdapterInstanceRecord } from "@/api/adapters";
import {
  getTagHistory,
  getAlarmRules,
  saveAlarmRule,
  deleteAlarmRule,
} from "@/api/scada";
import type {
  ScadaAlarmRule,
  AlarmType,
  AlarmSeverity,
  TrendSeries,
} from "@/api/scada";
import type { TagDefinition } from "@/api/types";
import { qualityLabel } from "@/api/types";
import { useTagValue } from "@/telemetry/useTelemetry";
import { useAuth } from "@/auth/AuthContext";

// ─────────────────────────────────────────── constants

type RangeKey = "15m" | "1h" | "24h" | "custom";

const RANGE_MS: Record<Exclude<RangeKey, "custom">, number> = {
  "15m": 15 * 60_000,
  "1h": 60 * 60_000,
  "24h": 24 * 60 * 60_000,
};

const RANGE_BUTTONS: { key: RangeKey; label: string }[] = [
  { key: "15m", label: "Last 15m" },
  { key: "1h", label: "Last 1h" },
  { key: "24h", label: "Last 24h" },
  { key: "custom", label: "Custom Range" },
];

const ALARM_TYPES: AlarmType[] = [
  "HighHigh",
  "High",
  "Low",
  "LowLow",
  "DigitalMatch",
];
const SEVERITIES: AlarmSeverity[] = ["Info", "Warning", "Critical"];

const DATA_TYPE_OPTIONS = [
  "float",
  "double",
  "int16",
  "uint16",
  "int32",
  "uint32",
  "int64",
  "uint64",
  "bool",
  "string",
];

// ─────────────────────────────────────────── component

export default function TagDetailPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const numericId = Number(id);

  const [tag, setTag] = useState<TagDefinition | null>(null);
  const [loadErr, setLoadErr] = useState<string | null>(null);
  const [activeTab, setActiveTab] = useState<"trend" | "settings" | "alarms">(
    "trend",
  );

  // Live value (SignalR bridge is mounted in AppLayout).
  const live = useTagValue(tag?.tagId);

  // ---- load tag ----
  useEffect(() => {
    let cancelled = false;
    if (!Number.isFinite(numericId)) {
      setLoadErr("Invalid tag id in URL.");
      return;
    }
    setLoadErr(null);
    getTag(numericId)
      .then((t) => !cancelled && setTag(t))
      .catch(
        (e) =>
          !cancelled &&
          setLoadErr(e instanceof Error ? e.message : "Failed to load tag"),
      );
    return () => {
      cancelled = true;
    };
  }, [numericId]);

  if (loadErr) {
    return (
      <div className="space-y-4">
        <BackLink onClick={() => navigate("/app/tags")} />
        <div className="px-4 py-3 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm">
          {loadErr}
        </div>
      </div>
    );
  }

  if (!tag) {
    return (
      <div className="px-4 py-16 text-center text-gray-500 flex items-center justify-center gap-2">
        <Loader2 size={16} className="animate-spin" /> Loading tag…
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <BackLink onClick={() => navigate("/app/tags")} />

      <TagHeader tag={tag} live={live} />

      {/* Tabs */}
      <div className="flex gap-1 border-b border-gray-800">
        {(
          [
            ["trend", "Trend & Historian", Activity],
            ["settings", "Tag Settings", SettingsIcon],
            ["alarms", "Bound Alarms", Bell],
          ] as const
        ).map(([key, label, Icon]) => (
          <button
            key={key}
            onClick={() => setActiveTab(key)}
            className={`flex items-center gap-1.5 px-4 py-2 text-xs font-medium border-b-2 -mb-px transition-colors ${
              activeTab === key
                ? "border-industrial-500 text-white"
                : "border-transparent text-gray-500 hover:text-gray-300"
            }`}
          >
            <Icon size={13} /> {label}
          </button>
        ))}
      </div>

      {activeTab === "trend" && <TrendTab tag={tag} live={live} />}
      {activeTab === "settings" && (
        <SettingsTab tag={tag} onSaved={setTag} />
      )}
      {activeTab === "alarms" && <AlarmsTab tag={tag} />}
    </div>
  );
}

// ─────────────────────────────────────────── back link

function BackLink({ onClick }: { onClick: () => void }) {
  return (
    <button
      onClick={onClick}
      className="flex items-center gap-1.5 text-xs text-gray-400 hover:text-white"
    >
      <ArrowLeft size={14} /> Back to Tags
    </button>
  );
}

// ─────────────────────────────────────────── header

type LiveValue = ReturnType<typeof useTagValue>;

function TagHeader({ tag, live }: { tag: TagDefinition; live: LiveValue }) {
  const q = live ? qualityLabel(live.quality) : null;
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg p-4">
      <div className="flex items-start justify-between flex-wrap gap-3">
        <div>
          <h2 className="text-xl font-semibold text-white">
            {tag.name || tag.tagId}
          </h2>
          <p className="text-xs text-gray-500 font-mono mt-0.5 break-all">
            {tag.tagId}
          </p>
        </div>
        <div className="text-right">
          <div className="text-3xl font-bold text-white tabular-nums">
            {live ? live.value.toFixed(2) : "—"}
            {tag.unit && (
              <span className="text-sm text-gray-500 ml-1">{tag.unit}</span>
            )}
          </div>
          <div className="text-xs mt-0.5 flex items-center justify-end gap-2">
            {q ? (
              <span className={q.color}>● {q.label}</span>
            ) : (
              <span className="text-gray-600">● No live data</span>
            )}
          </div>
        </div>
      </div>

      <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-5 gap-3 mt-4">
        <Meta label="Protocol" value={tag.protocol || "—"} />
        <Meta label="Address" value={tag.address || "—"} mono />
        <Meta label="Data Type" value={tag.dataType} mono />
        <Meta
          label="Access"
          value={tag.isCalculated ? "Calculated" : tag.writable ? "R/W" : "Read"}
        />
        <Meta
          label="Last Updated"
          value={live ? new Date(live.timestamp).toLocaleTimeString() : "—"}
        />
      </div>
    </div>
  );
}

function Meta({
  label,
  value,
  mono,
}: {
  label: string;
  value: string;
  mono?: boolean;
}) {
  return (
    <div>
      <div className="text-[10px] uppercase tracking-wider text-gray-600">
        {label}
      </div>
      <div
        className={`text-sm text-gray-200 truncate ${mono ? "font-mono text-xs" : ""}`}
        title={value}
      >
        {value}
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── trend tab

function TrendTab({ tag, live }: { tag: TagDefinition; live: LiveValue }) {
  const [rangeKey, setRangeKey] = useState<RangeKey>("1h");
  const [customFrom, setCustomFrom] = useState("");
  const [customTo, setCustomTo] = useState("");

  const [series, setSeries] = useState<TrendSeries | null>(null);
  const [loading, setLoading] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const [livePoints, setLivePoints] = useState<
    { ts: number; value: number }[]
  >([]);
  const lastLiveTsRef = useRef(0);

  // Resolve [from, to] window from the active range selection.
  const { fromIso, toIso } = useMemo(() => {
    if (rangeKey === "custom") {
      const f = customFrom ? new Date(customFrom) : null;
      const t = customTo ? new Date(customTo) : null;
      if (f && t && f < t) {
        return { fromIso: f.toISOString(), toIso: t.toISOString() };
      }
      const now = new Date();
      return {
        fromIso: new Date(now.getTime() - RANGE_MS["1h"]).toISOString(),
        toIso: now.toISOString(),
      };
    }
    const now = new Date();
    return {
      fromIso: new Date(now.getTime() - RANGE_MS[rangeKey]).toISOString(),
      toIso: now.toISOString(),
    };
  }, [rangeKey, customFrom, customTo]);

  const fetchHistory = useCallback(async () => {
    setLoading(true);
    setErr(null);
    try {
      const s = await getTagHistory(tag.tagId, fromIso, toIso, 1000);
      setSeries(s);
      // Yeni aralık çekildiğinde canlı üst-katmanı sıfırla.
      setLivePoints([]);
      lastLiveTsRef.current = 0;
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Failed to load history");
    } finally {
      setLoading(false);
    }
  }, [tag.tagId, fromIso, toIso]);

  useEffect(() => {
    fetchHistory();
  }, [fetchHistory]);

  // Canlı telemetriyi grafiğe ekle — yalnızca "şimdi"de biten preset aralıklar için.
  useEffect(() => {
    if (!live || rangeKey === "custom") return;
    const ts = new Date(live.timestamp).getTime();
    if (!Number.isFinite(ts) || ts <= lastLiveTsRef.current) return;
    lastLiveTsRef.current = ts;
    const minTs = new Date(fromIso).getTime();
    setLivePoints((prev) =>
      [...prev, { ts, value: live.value }]
        .filter((p) => p.ts >= minTs)
        .slice(-600),
    );
  }, [live, rangeKey, fromIso]);

  // Geçmiş + canlı noktaları tek seride birleştir (zaman damgasına göre tekilleştir).
  const chartData = useMemo(() => {
    const map = new Map<number, number>();
    for (const p of series?.points ?? []) {
      map.set(new Date(p.timestamp).getTime(), p.value);
    }
    for (const p of livePoints) map.set(p.ts, p.value);
    return Array.from(map.entries())
      .sort((a, b) => a[0] - b[0])
      .map(([ts, value]) => ({ ts, value }));
  }, [series, livePoints]);

  const yDomain = useMemo<[number, number]>(() => {
    if (chartData.length === 0) return [0, 1];
    let min = Infinity;
    let max = -Infinity;
    for (const d of chartData) {
      if (d.value < min) min = d.value;
      if (d.value > max) max = d.value;
    }
    if (min === max) return [min - 1, max + 1];
    const pad = (max - min) * 0.1;
    return [min - pad, max + pad];
  }, [chartData]);

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg">
      {/* Range selector */}
      <div className="flex items-center justify-between flex-wrap gap-3 px-4 py-3 border-b border-gray-800">
        <div className="flex items-center gap-1 flex-wrap">
          {RANGE_BUTTONS.map((r) => (
            <button
              key={r.key}
              onClick={() => setRangeKey(r.key)}
              className={`text-xs px-2.5 py-1 rounded transition-colors ${
                rangeKey === r.key
                  ? "bg-industrial-600 text-white font-medium"
                  : "text-gray-400 hover:text-gray-200 hover:bg-gray-800"
              }`}
            >
              {r.label}
            </button>
          ))}
        </div>
        <div className="flex items-center gap-3 text-xs text-gray-500">
          {series && (
            <>
              <span>
                min{" "}
                <span className="text-gray-300 tabular-nums">
                  {series.min.toFixed(2)}
                </span>
              </span>
              <span>
                max{" "}
                <span className="text-gray-300 tabular-nums">
                  {series.max.toFixed(2)}
                </span>
              </span>
              <span>
                avg{" "}
                <span className="text-gray-300 tabular-nums">
                  {series.avg.toFixed(2)}
                </span>
              </span>
              <span className="text-gray-600">{series.rawCount} pts</span>
            </>
          )}
          <button
            onClick={fetchHistory}
            disabled={loading}
            title="Refresh"
            className="p-1 rounded hover:bg-gray-800 text-gray-400 hover:text-white disabled:opacity-40"
          >
            <RefreshCw size={13} className={loading ? "animate-spin" : ""} />
          </button>
        </div>
      </div>

      {/* Custom range pickers */}
      {rangeKey === "custom" && (
        <div className="flex items-end gap-3 px-4 py-3 border-b border-gray-800 flex-wrap">
          <label className="text-xs text-gray-400">
            <span className="block mb-1">From</span>
            <input
              type="datetime-local"
              value={customFrom}
              onChange={(e) => setCustomFrom(e.target.value)}
              className="px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
            />
          </label>
          <label className="text-xs text-gray-400">
            <span className="block mb-1">To</span>
            <input
              type="datetime-local"
              value={customTo}
              onChange={(e) => setCustomTo(e.target.value)}
              className="px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
            />
          </label>
          <button
            onClick={fetchHistory}
            className="px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
          >
            Apply
          </button>
          {rangeKey === "custom" && (!customFrom || !customTo) && (
            <span className="text-[11px] text-gray-600 pb-1.5">
              Pick both dates (defaults to last 1h).
            </span>
          )}
        </div>
      )}

      {/* Chart */}
      <div className="h-80 p-3 relative">
        {loading && chartData.length === 0 && (
          <div className="absolute inset-0 flex items-center justify-center text-gray-500">
            <Loader2 size={18} className="animate-spin" />
          </div>
        )}
        {err && chartData.length === 0 && (
          <div className="absolute inset-0 flex items-center justify-center text-red-400 text-sm text-center px-4">
            {err}
          </div>
        )}
        {!loading && !err && chartData.length === 0 && (
          <div className="absolute inset-0 flex items-center justify-center text-gray-500 text-sm">
            No historical data in this range.
          </div>
        )}
        {chartData.length > 0 && (
          <ResponsiveContainer width="100%" height="100%">
            <LineChart
              data={chartData}
              margin={{ top: 6, right: 12, left: 0, bottom: 0 }}
            >
              <defs>
                <linearGradient id="tagTrend" x1="0" y1="0" x2="0" y2="1">
                  <stop offset="0%" stopColor="#22d3ee" stopOpacity={0.9} />
                  <stop offset="100%" stopColor="#22d3ee" stopOpacity={0.9} />
                </linearGradient>
              </defs>
              <CartesianGrid
                strokeDasharray="3 3"
                stroke="#1e293b"
                strokeOpacity={0.6}
              />
              <XAxis
                dataKey="ts"
                type="number"
                domain={["dataMin", "dataMax"]}
                scale="time"
                tick={{ fontSize: 10, fill: "#64748b" }}
                tickFormatter={(ts: number) =>
                  new Date(ts).toLocaleTimeString([], {
                    hour: "2-digit",
                    minute: "2-digit",
                  })
                }
                axisLine={false}
                tickLine={false}
              />
              <YAxis
                domain={yDomain}
                tick={{ fontSize: 10, fill: "#64748b" }}
                tickFormatter={(v: number) => v.toFixed(1)}
                axisLine={false}
                tickLine={false}
                width={44}
              />
              <Tooltip
                cursor={{ stroke: "#64748b", strokeDasharray: "4 4" }}
                contentStyle={{
                  background: "#0f172a",
                  border: "1px solid #334155",
                  borderRadius: 6,
                  fontSize: 12,
                }}
                labelFormatter={(ts) => new Date(Number(ts)).toLocaleString()}
                formatter={(v) => [Number(v).toFixed(3), tag.unit || "value"]}
              />
              {yDomain[0] < 0 && yDomain[1] > 0 && (
                <ReferenceLine y={0} stroke="#475569" strokeDasharray="2 2" />
              )}
              <Line
                type="monotone"
                dataKey="value"
                stroke="#22d3ee"
                strokeWidth={1.8}
                dot={false}
                activeDot={{ r: 3, strokeWidth: 0 }}
                isAnimationActive={false}
              />
            </LineChart>
          </ResponsiveContainer>
        )}
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── settings tab

function SettingsTab({
  tag,
  onSaved,
}: {
  tag: TagDefinition;
  onSaved: (t: TagDefinition) => void;
}) {
  // Etiket yapılandırmasını düzenleme: Supervisor+ (etiket yönetimi).
  const canEdit = useAuth().hasRole("supervisor");
  const [form, setForm] = useState<TagDefinition>({ ...tag });
  const [adapters, setAdapters] = useState<AdapterInstanceRecord[]>([]);
  const [saving, setSaving] = useState(false);
  const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);

  useEffect(() => {
    setForm({ ...tag });
  }, [tag]);

  useEffect(() => {
    listAdapters()
      .then((list) => setAdapters(list.map((s) => s.instance)))
      .catch(() => setAdapters([]));
  }, []);

  const save = async () => {
    if (form.id == null) {
      setMsg({ ok: false, text: "Tag has no database id." });
      return;
    }
    setSaving(true);
    setMsg(null);
    try {
      const updated = await updateTag(form.id, form);
      onSaved(updated);
      setMsg({ ok: true, text: "Settings saved." });
    } catch (e) {
      setMsg({
        ok: false,
        text: e instanceof Error ? e.message : "Save failed",
      });
    } finally {
      setSaving(false);
    }
  };

  const set = <K extends keyof TagDefinition>(k: K, v: TagDefinition[K]) =>
    setForm((f) => ({ ...f, [k]: v }));

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg p-4 max-w-2xl">
      {msg && (
        <div
          className={`mb-3 px-3 py-2 rounded text-sm border ${
            msg.ok
              ? "bg-green-900/30 border-green-800 text-green-300"
              : "bg-red-900/30 border-red-800 text-red-300"
          }`}
        >
          {msg.text}
        </div>
      )}

      <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
        <TextField
          label="Tag Name"
          value={form.name}
          onChange={(v) => set("name", v)}
        />
        <TextField
          label="Engineering Units"
          value={form.unit}
          onChange={(v) => set("unit", v)}
        />
        <TextField
          label="Address (NodeId / Register / Topic)"
          value={form.address}
          onChange={(v) => set("address", v)}
          mono
        />
        <SelectField
          label="Data Type"
          value={form.dataType}
          options={DATA_TYPE_OPTIONS}
          onChange={(v) => set("dataType", v)}
        />
        <label className="block text-sm">
          <span className="text-gray-400 text-xs">Adapter / Device Instance</span>
          <select
            value={form.adapterInstance}
            onChange={(e) => {
              const id = e.target.value;
              const a = adapters.find((x) => x.id === id);
              const s = (a?.protocol ?? "").toLowerCase();
              const proto = s.includes("opc")
                ? "opcua"
                : s.includes("modbus")
                  ? "modbus"
                  : a
                    ? "mqtt"
                    : form.protocol;
              setForm((f) => ({ ...f, adapterInstance: id, protocol: proto }));
            }}
            className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
          >
            {form.adapterInstance &&
              !adapters.some((a) => a.id === form.adapterInstance) && (
                <option value={form.adapterInstance}>{form.adapterInstance}</option>
              )}
            {adapters.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name ? `${a.name} (${a.id})` : a.id}
              </option>
            ))}
          </select>
        </label>
        <TextField
          label="Scan Rate (ms, 0 = adapter default)"
          value={String(form.scanRateMs)}
          onChange={(v) => set("scanRateMs", Number(v) || 0)}
          type="number"
        />
        <TextField
          label="Deadband (0 = global default)"
          value={String(form.deadband)}
          onChange={(v) => set("deadband", Number(v) || 0)}
          type="number"
        />
      </div>

      {/* Ölçekleme (raw → engineering) parametreleri */}
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3 mt-3">
        {(
          [
            ["Raw Min", "rawMin"],
            ["Raw Max", "rawMax"],
            ["Scaled Min", "scaledMin"],
            ["Scaled Max", "scaledMax"],
          ] as const
        ).map(([label, key]) => (
          <TextField
            key={key}
            label={label}
            type="number"
            value={form[key] != null ? String(form[key]) : ""}
            onChange={(v) => set(key, v === "" ? null : Number(v))}
          />
        ))}
      </div>

      <div className="mt-3">
        <TextField
          label="Description"
          value={form.description}
          onChange={(v) => set("description", v)}
        />
      </div>

      <div className="flex items-center gap-6 mt-4">
        <label className="flex items-center gap-2 text-sm text-gray-300">
          <input
            type="checkbox"
            checked={form.enabled}
            onChange={(e) => set("enabled", e.target.checked)}
            className="rounded bg-gray-800 border-gray-600"
          />
          Enabled
        </label>
        {!form.isCalculated && (
          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.writable}
              onChange={(e) => set("writable", e.target.checked)}
              className="rounded bg-gray-800 border-gray-600"
            />
            Writable (accepts control commands)
          </label>
        )}
      </div>

      <div className="mt-5 flex justify-end items-center gap-3">
        {!canEdit && (
          <span className="text-xs text-gray-500">
            Read-only — Supervisor role required to edit tags.
          </span>
        )}
        {canEdit && (
          <button
            onClick={save}
            disabled={saving}
            className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
          >
            {saving && <Loader2 size={12} className="animate-spin" />}
            Save Settings
          </button>
        )}
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── alarms tab

const emptyRule = (tagId: string): Partial<ScadaAlarmRule> => ({
  tagId,
  name: "",
  severity: "Warning",
  alarmType: "High",
  thresholdValue: 0,
  deadband: 0,
  isEnabled: true,
  notifyEmail: false,
});

function AlarmsTab({ tag }: { tag: TagDefinition }) {
  // Alarm kuralı yönetimi (ekle/düzenle/sil): Supervisor+.
  const canManage = useAuth().hasRole("supervisor");
  const [rules, setRules] = useState<ScadaAlarmRule[]>([]);
  const [loading, setLoading] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const [editing, setEditing] = useState<Partial<ScadaAlarmRule> | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<ScadaAlarmRule | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setErr(null);
    try {
      const all = await getAlarmRules();
      setRules(all.filter((r) => r.tagId === tag.tagId));
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Failed to load alarms");
    } finally {
      setLoading(false);
    }
  }, [tag.tagId]);

  useEffect(() => {
    load();
  }, [load]);

  const removeRule = async () => {
    if (!deleteTarget) return;
    try {
      await deleteAlarmRule(deleteTarget.id);
      setDeleteTarget(null);
      await load();
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Delete failed");
    }
  };

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg">
      <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
        <h3 className="text-sm font-semibold text-white">
          Alarm Rules bound to this tag
        </h3>
        {canManage && (
        <button
          onClick={() => setEditing(emptyRule(tag.tagId))}
          className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
        >
          <Plus size={14} /> New Alarm
        </button>
        )}
      </div>

      {err && (
        <div className="px-4 py-2 text-sm text-red-300 bg-red-900/20 border-b border-red-900/40">
          {err}
        </div>
      )}

      {loading ? (
        <div className="px-4 py-10 text-center text-gray-500 flex items-center justify-center gap-2">
          <Loader2 size={16} className="animate-spin" /> Loading…
        </div>
      ) : rules.length === 0 ? (
        <div className="px-4 py-10 text-center text-gray-500 text-sm">
          No alarm rules bound to this tag yet.
        </div>
      ) : (
        <table className="w-full text-sm">
          <thead className="bg-gray-950 text-gray-400 text-left">
            <tr>
              <th className="px-4 py-2 font-medium">Name</th>
              <th className="px-4 py-2 font-medium">Type</th>
              <th className="px-4 py-2 font-medium">Severity</th>
              <th className="px-4 py-2 font-medium">Threshold</th>
              <th className="px-4 py-2 font-medium">Deadband</th>
              <th className="px-4 py-2 font-medium">Status</th>
              <th className="px-4 py-2 font-medium w-20">Actions</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-gray-800">
            {rules.map((r) => (
              <tr key={r.id} className="hover:bg-gray-800/40">
                <td className="px-4 py-2 text-gray-200">{r.name || "—"}</td>
                <td className="px-4 py-2 text-gray-300">{r.alarmType}</td>
                <td className="px-4 py-2">
                  <SeverityBadge severity={r.severity} />
                </td>
                <td className="px-4 py-2 text-gray-300 tabular-nums">
                  {r.thresholdValue}
                </td>
                <td className="px-4 py-2 text-gray-500 tabular-nums">
                  {r.deadband}
                </td>
                <td className="px-4 py-2">
                  <span
                    className={`inline-block px-2 py-0.5 rounded-full text-xs ${
                      r.isEnabled
                        ? "bg-green-900/50 text-green-400 border border-green-800"
                        : "bg-gray-800 text-gray-500 border border-gray-700"
                    }`}
                  >
                    {r.isEnabled ? "Enabled" : "Disabled"}
                  </span>
                </td>
                <td className="px-4 py-2">
                  {canManage ? (
                    <div className="flex gap-1">
                      <button
                        onClick={() => setEditing(r)}
                        className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-white"
                        title="Edit"
                      >
                        <Edit size={14} />
                      </button>
                      <button
                        onClick={() => setDeleteTarget(r)}
                        className="p-1 rounded hover:bg-red-900/40 text-gray-400 hover:text-red-400"
                        title="Delete"
                      >
                        <Trash2 size={14} />
                      </button>
                    </div>
                  ) : (
                    <span className="text-gray-700">—</span>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {editing && (
        <AlarmEditor
          rule={editing}
          onClose={() => setEditing(null)}
          onSaved={async () => {
            setEditing(null);
            await load();
          }}
        />
      )}

      {deleteTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm mx-4 p-6 text-center">
            <Trash2 size={32} className="mx-auto text-red-400 mb-3" />
            <p className="text-gray-200 text-sm mb-1">Delete this alarm rule?</p>
            <p className="text-gray-500 text-xs mb-4">{deleteTarget.name}</p>
            <div className="flex justify-center gap-3">
              <button
                onClick={() => setDeleteTarget(null)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button
                onClick={removeRule}
                className="px-4 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600"
              >
                Delete
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

function SeverityBadge({ severity }: { severity: AlarmSeverity }) {
  const cls =
    severity === "Critical"
      ? "bg-red-900/50 text-red-400 border-red-800"
      : severity === "Warning"
        ? "bg-amber-900/40 text-amber-400 border-amber-800"
        : "bg-sky-900/40 text-sky-400 border-sky-800";
  return (
    <span
      className={`inline-block px-2 py-0.5 rounded-full text-xs border ${cls}`}
    >
      {severity}
    </span>
  );
}

// ─────────────────────────────────────────── alarm editor modal

function AlarmEditor({
  rule,
  onClose,
  onSaved,
}: {
  rule: Partial<ScadaAlarmRule>;
  onClose: () => void;
  onSaved: () => void;
}) {
  const [form, setForm] = useState<Partial<ScadaAlarmRule>>({ ...rule });
  const [saving, setSaving] = useState(false);
  const [err, setErr] = useState<string | null>(null);

  const set = <K extends keyof ScadaAlarmRule>(
    k: K,
    v: ScadaAlarmRule[K],
  ) => setForm((f) => ({ ...f, [k]: v }));

  const save = async () => {
    if (!form.name?.trim()) {
      setErr("Alarm name is required.");
      return;
    }
    setSaving(true);
    setErr(null);
    try {
      await saveAlarmRule(form);
      onSaved();
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Save failed");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-md mx-4">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white">
            {form.id ? "Edit Alarm Rule" : "New Alarm Rule"}
          </h3>
          <button
            onClick={onClose}
            className="text-gray-500 hover:text-white"
          >
            <X size={16} />
          </button>
        </div>
        <div className="p-4 space-y-3">
          {err && (
            <div className="px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-xs">
              {err}
            </div>
          )}
          <TextField
            label="Alarm Name"
            value={form.name ?? ""}
            onChange={(v) => set("name", v)}
          />
          <div className="grid grid-cols-2 gap-3">
            <SelectField
              label="Alarm Type"
              value={form.alarmType ?? "High"}
              options={ALARM_TYPES}
              onChange={(v) => set("alarmType", v as AlarmType)}
            />
            <SelectField
              label="Severity"
              value={form.severity ?? "Warning"}
              options={SEVERITIES}
              onChange={(v) => set("severity", v as AlarmSeverity)}
            />
          </div>
          <div className="grid grid-cols-2 gap-3">
            <TextField
              label="Threshold"
              value={String(form.thresholdValue ?? 0)}
              onChange={(v) => set("thresholdValue", Number(v) || 0)}
              type="number"
            />
            <TextField
              label="Deadband"
              value={String(form.deadband ?? 0)}
              onChange={(v) => set("deadband", Number(v) || 0)}
              type="number"
            />
          </div>
          <div className="flex items-center gap-6">
            <label className="flex items-center gap-2 text-sm text-gray-300">
              <input
                type="checkbox"
                checked={form.isEnabled ?? true}
                onChange={(e) => set("isEnabled", e.target.checked)}
                className="rounded bg-gray-800 border-gray-600"
              />
              Enabled
            </label>
            <label className="flex items-center gap-2 text-sm text-gray-300">
              <input
                type="checkbox"
                checked={form.notifyEmail ?? false}
                onChange={(e) => set("notifyEmail", e.target.checked)}
                className="rounded bg-gray-800 border-gray-600"
              />
              Email notification
            </label>
          </div>
          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.autoCreateWorkOrder ?? false}
              onChange={(e) => set("autoCreateWorkOrder", e.target.checked)}
              className="rounded bg-gray-800 border-gray-600"
            />
            Auto-create maintenance work order on trigger
          </label>
        </div>
        <div className="px-4 py-3 border-t border-gray-800 flex justify-end gap-2">
          <button
            onClick={onClose}
            className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
          >
            Cancel
          </button>
          <button
            onClick={save}
            disabled={saving}
            className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
          >
            {saving && <Loader2 size={12} className="animate-spin" />}
            Save
          </button>
        </div>
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── form primitives

function TextField({
  label,
  value,
  onChange,
  type = "text",
  mono,
}: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  type?: string;
  mono?: boolean;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <input
        type={type}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className={`mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600 ${
          mono ? "font-mono text-xs" : ""
        }`}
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
  options: readonly string[];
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
