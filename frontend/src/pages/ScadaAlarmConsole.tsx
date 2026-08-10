// =====================================================
// EdgeGateway — SCADA alarm konsolu
// Aktif/geçmiş alarm listesi, filtreler, onaylama ve kural yönetimi.
// =====================================================

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  Bell,
  Check,
  Filter,
  Loader2,
  Plus,
  RefreshCw,
  Search,
  Trash2,
  X,
} from "lucide-react";
import {
  acknowledgeAlarm,
  acknowledgeAllAlarms,
  shelveAlarm,
  deleteAlarmRule,
  getActiveAlarms,
  getAlarmHistory,
  getAlarmRules,
  getAlarmSummary,
  isAlarmActive,
  isAlarmUnacked,
  saveAlarmRule,
  type AlarmSeverity,
  type AlarmType,
  type ScadaAlarmEvent,
  type ScadaAlarmRule,
  type ScadaAlarmSummary,
} from "@/api/scada";
import { getTags } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import { useAlarmStream } from "@/telemetry/useTelemetry";
import { useAuth } from "@/auth/AuthContext";

type Tab = "active" | "history" | "rules";
type SeverityFilter = "All" | AlarmSeverity;

const SEVERITY_STYLE: Record<AlarmSeverity, string> = {
  Critical: "bg-red-500/10 text-red-400 border-red-800",
  Warning: "bg-amber-500/10 text-amber-400 border-amber-800",
  Info: "bg-blue-500/10 text-blue-400 border-blue-800",
};

const STATE_STYLE: Record<string, string> = {
  ActiveUnack: "text-red-400",
  ActiveAck: "text-amber-400",
  ClearedUnack: "text-sky-400",
  ClearedAck: "text-slate-500",
};

export default function ScadaAlarmConsole() {
  // Alarm onaylama/susturma: Operator+; kural yönetimi (ekle/sil): Supervisor+.
  const { hasRole } = useAuth();
  const canAck = hasRole("operator");
  const canManageRules = hasRole("supervisor");

  const [tab, setTab] = useState<Tab>("active");
  const [events, setEvents] = useState<ScadaAlarmEvent[]>([]);
  const [rules, setRules] = useState<ScadaAlarmRule[]>([]);
  const [summary, setSummary] = useState<ScadaAlarmSummary | null>(null);
  const [tags, setTags] = useState<TagDefinition[]>([]);

  const [severity, setSeverity] = useState<SeverityFilter>("All");
  const [search, setSearch] = useState("");
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [ruleModalOpen, setRuleModalOpen] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      const [evts, sum] = await Promise.all([
        tab === "history" ? getAlarmHistory(500) : getActiveAlarms(),
        getAlarmSummary(),
      ]);
      setEvents(evts);
      setSummary(sum);
      if (tab === "rules") setRules(await getAlarmRules());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Alarm verisi alınamadı");
    } finally {
      setLoading(false);
    }
  }, [tab]);

  useEffect(() => {
    setLoading(true);
    load();
    const iv = setInterval(load, 10_000);
    return () => clearInterval(iv);
  }, [load]);

  useEffect(() => {
    getTags()
      .then(setTags)
      .catch(() => setTags([]));
  }, []);

  useAlarmStream(
    useCallback(() => {
      load();
    }, [load]),
  );

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    return events.filter((e) => {
      if (severity !== "All" && e.severity !== severity) return false;
      if (!q) return true;
      return (
        e.ruleName.toLowerCase().includes(q) ||
        e.tagId.toLowerCase().includes(q)
      );
    });
  }, [events, severity, search]);

  const ack = async (id: number) => {
    try {
      await acknowledgeAlarm(id, "operator");
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Onaylanamadı");
    }
  };

  const ackAll = async () => {
    try {
      await acknowledgeAllAlarms("operator");
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Toplu onay başarısız");
    }
  };

  // Alarmı süreli olarak rafa kaldır (time-bound suppression) — süre + neden istenir.
  const shelve = async (id: number) => {
    const minsStr = window.prompt("Shelve for how many minutes? (1–1440)", "30");
    if (minsStr === null) return;
    const mins = Math.max(1, Math.min(1440, Number(minsStr) || 30));
    const reason = window.prompt("Reason (optional):", "Planned maintenance") ?? "";
    try {
      await shelveAlarm(id, mins, reason, "operator");
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Rafa kaldırılamadı");
    }
  };

  const removeRule = async (id: string) => {
    if (!window.confirm("Bu alarm kuralı silinsin mi?")) return;
    try {
      await deleteAlarmRule(id);
      setRules(await getAlarmRules());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Kural silinemedi");
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Bell size={20} className="text-industrial-500" />
          Alarm Console
        </h2>
        <div className="flex gap-2">
          <button
            onClick={load}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <RefreshCw size={13} /> Refresh
          </button>
          {tab === "rules"
            ? canManageRules && (
                <button
                  onClick={() => setRuleModalOpen(true)}
                  className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
                >
                  <Plus size={13} /> New Rule
                </button>
              )
            : canAck && (
                <button
                  onClick={ackAll}
                  disabled={!summary?.unacknowledged}
                  className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-emerald-600 text-white hover:bg-emerald-500 disabled:opacity-40"
                >
                  <Check size={13} /> Acknowledge All
                </button>
              )}
        </div>
      </div>

      {/* özet kartları */}
      {summary && (
        <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
          <Stat label="Critical" value={summary.criticalActive} tone="red" />
          <Stat label="Warning" value={summary.warningActive} tone="amber" />
          <Stat
            label="Unacknowledged"
            value={summary.unacknowledged}
            tone="sky"
          />
          <Stat label="Today" value={summary.totalToday} tone="slate" />
        </div>
      )}

      {error && (
        <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
          <span className="flex items-center gap-2">
            <AlertTriangle size={14} /> {error}
          </span>
          <button onClick={() => setError(null)}>
            <X size={14} />
          </button>
        </div>
      )}

      {/* sekmeler */}
      <div className="flex gap-1 border-b border-gray-800">
        {(["active", "history", "rules"] as Tab[]).map((t) => (
          <button
            key={t}
            onClick={() => setTab(t)}
            className={`px-4 py-2 text-xs font-medium border-b-2 -mb-px transition-colors ${
              tab === t
                ? "border-industrial-500 text-white"
                : "border-transparent text-gray-500 hover:text-gray-300"
            }`}
          >
            {t === "active" ? "Active" : t === "history" ? "History" : "Rules"}
          </button>
        ))}
      </div>

      {/* filtreler */}
      {tab !== "rules" && (
        <div className="flex gap-2 flex-wrap items-center">
          <div className="relative">
            <Search
              size={13}
              className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
            />
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Rule or tag…"
              className="pl-8 pr-3 py-1.5 rounded bg-gray-900 border border-gray-700 text-xs text-gray-200 w-52"
            />
          </div>
          <Filter size={13} className="text-gray-500" />
          {(["All", "Critical", "Warning", "Info"] as SeverityFilter[]).map(
            (s) => (
              <button
                key={s}
                onClick={() => setSeverity(s)}
                className={`px-2.5 py-1 rounded text-xs ${
                  severity === s
                    ? "bg-industrial-600 text-white"
                    : "bg-gray-900 text-gray-400 hover:text-gray-200"
                }`}
              >
                {s}
              </button>
            ),
          )}
        </div>
      )}

      {/* içerik */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        {loading ? (
          <div className="px-4 py-10 text-center text-gray-500 flex items-center justify-center gap-2">
            <Loader2 size={16} className="animate-spin" /> Loading…
          </div>
        ) : tab === "rules" ? (
          <RulesTable rules={rules} onDelete={removeRule} canManage={canManageRules} />
        ) : filtered.length === 0 ? (
          <div className="px-4 py-10 text-center text-gray-500 text-sm">
            {tab === "active" ? "No active alarms." : "No alarm history."}
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-gray-950 text-gray-400 text-left">
                <tr>
                  <th className="px-3 py-2 font-medium">Severity</th>
                  <th className="px-3 py-2 font-medium">Rule</th>
                  <th className="px-3 py-2 font-medium">Tag</th>
                  <th className="px-3 py-2 font-medium">Type</th>
                  <th className="px-3 py-2 font-medium">Value / Limit</th>
                  <th className="px-3 py-2 font-medium">State</th>
                  <th className="px-3 py-2 font-medium">Esc</th>
                  <th className="px-3 py-2 font-medium">Occurred</th>
                  <th className="px-3 py-2 font-medium w-20">Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {filtered.map((e) => (
                  <tr
                    key={e.id}
                    className={`hover:bg-gray-800/40 ${
                      e.state === "ActiveUnack" && e.severity === "Critical"
                        ? "bg-red-950/20"
                        : ""
                    }`}
                  >
                    <td className="px-3 py-2">
                      <span
                        className={`inline-flex rounded-full px-2 py-0.5 text-[10px] font-semibold border ${SEVERITY_STYLE[e.severity]}`}
                      >
                        {e.severity}
                      </span>
                    </td>
                    <td className="px-3 py-2 text-white">{e.ruleName}</td>
                    <td className="px-3 py-2 text-gray-400 font-mono text-xs">
                      {e.tagId}
                    </td>
                    <td className="px-3 py-2 text-gray-400 text-xs">
                      {e.alarmType}
                    </td>
                    <td className="px-3 py-2 font-mono text-xs">
                      <span className="text-white">
                        {e.valueAtTrigger.toFixed(2)}
                      </span>
                      <span className="text-gray-600">
                        {" "}
                        / {e.thresholdValue.toFixed(2)}
                      </span>
                    </td>
                    <td
                      className={`px-3 py-2 text-xs font-medium ${STATE_STYLE[e.state] ?? "text-gray-400"}`}
                    >
                      {e.state}
                    </td>
                    <td className="px-3 py-2 text-xs text-gray-500 text-center">
                      {e.escalationCount > 0 ? (
                        <span
                          title={`${e.escalationCount}x escalate edildi, son: ${e.escalatedAt ? new Date(e.escalatedAt).toLocaleTimeString() : "—"}`}
                          className="inline-flex items-center gap-0.5 rounded bg-amber-500/10 border border-amber-500/20 px-1.5 py-0.5 text-[10px] font-semibold text-amber-400"
                        >
                          {e.escalationCount}x
                        </span>
                      ) : (
                        <span className="text-gray-700">—</span>
                      )}
                    </td>
                    <td className="px-3 py-2 text-gray-500 text-xs font-mono whitespace-nowrap">
                      {new Date(e.triggeredAt).toLocaleTimeString()}
                    </td>
                    <td className="px-3 py-2">
                      <div className="flex items-center gap-1.5">
                        {isAlarmUnacked(e.state) && canAck ? (
                          <button
                            onClick={() => ack(e.id)}
                            className="rounded bg-emerald-600/20 px-2.5 py-1 text-xs font-medium text-emerald-400 hover:bg-emerald-600/30"
                          >
                            Ack
                          </button>
                        ) : (
                          <span
                            className="text-xs text-gray-600"
                            title={e.acknowledgedBy ?? ""}
                          >
                            {isAlarmActive(e.state) ? "acked" : "closed"}
                          </span>
                        )}
                        {isAlarmActive(e.state) && canAck && (
                          <button
                            onClick={() => shelve(e.id)}
                            title="Shelve — time-bound suppression"
                            className="rounded bg-sky-600/20 px-2.5 py-1 text-xs font-medium text-sky-400 hover:bg-sky-600/30"
                          >
                            Shelve
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {ruleModalOpen && (
        <RuleModal
          tags={tags}
          onClose={() => setRuleModalOpen(false)}
          onSaved={async () => {
            setRuleModalOpen(false);
            setRules(await getAlarmRules());
          }}
        />
      )}
    </div>
  );
}

// ------------------------------------------------------------- alt bileşenler

function Stat({
  label,
  value,
  tone,
}: {
  label: string;
  value: number;
  tone: string;
}) {
  const color =
    tone === "red"
      ? "text-red-400"
      : tone === "amber"
        ? "text-amber-400"
        : tone === "sky"
          ? "text-sky-400"
          : "text-gray-300";

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-3">
      <div className={`text-2xl font-bold ${color}`}>{value}</div>
      <div className="text-[10px] uppercase tracking-wider text-gray-500 mt-0.5">
        {label}
      </div>
    </div>
  );
}

function RulesTable({
  rules,
  onDelete,
  canManage,
}: {
  rules: ScadaAlarmRule[];
  onDelete: (id: string) => void;
  canManage: boolean;
}) {
  if (rules.length === 0) {
    return (
      <div className="px-4 py-10 text-center text-gray-500 text-sm">
        No alarm rules configured. Create one to start monitoring tag limits.
      </div>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <thead className="bg-gray-950 text-gray-400 text-left">
          <tr>
            <th className="px-3 py-2 font-medium">Name</th>
            <th className="px-3 py-2 font-medium">Tag</th>
            <th className="px-3 py-2 font-medium">Type</th>
            <th className="px-3 py-2 font-medium">Threshold</th>
            <th className="px-3 py-2 font-medium">Deadband</th>
            <th className="px-3 py-2 font-medium">Severity</th>
            <th className="px-3 py-2 font-medium">Email</th>
            <th className="px-3 py-2 font-medium">Enabled</th>
            <th className="px-3 py-2 font-medium w-12" />
          </tr>
        </thead>
        <tbody className="divide-y divide-gray-800">
          {rules.map((r) => (
            <tr key={r.id} className="hover:bg-gray-800/40">
              <td className="px-3 py-2 text-white">{r.name || "—"}</td>
              <td className="px-3 py-2 text-gray-400 font-mono text-xs">
                {r.tagId}
              </td>
              <td className="px-3 py-2 text-gray-300 text-xs">{r.alarmType}</td>
              <td className="px-3 py-2 font-mono text-xs text-gray-200">
                {r.thresholdValue}
              </td>
              <td className="px-3 py-2 font-mono text-xs text-gray-500">
                {r.deadband}
              </td>
              <td className="px-3 py-2">
                <span
                  className={`inline-flex rounded-full px-2 py-0.5 text-[10px] font-semibold border ${SEVERITY_STYLE[r.severity]}`}
                >
                  {r.severity}
                </span>
              </td>
              <td className="px-3 py-2 text-xs">{r.notifyEmail ? "✓" : "—"}</td>
              <td className="px-3 py-2 text-xs">{r.isEnabled ? "✓" : "—"}</td>
              <td className="px-3 py-2">
                {canManage && (
                  <button
                    onClick={() => onDelete(r.id)}
                    className="text-gray-500 hover:text-red-400"
                  >
                    <Trash2 size={14} />
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function RuleModal({
  tags,
  onClose,
  onSaved,
}: {
  tags: TagDefinition[];
  onClose: () => void;
  onSaved: () => void;
}) {
  const [form, setForm] = useState<Partial<ScadaAlarmRule>>({
    tagId: "",
    name: "",
    severity: "Warning",
    alarmType: "High",
    thresholdValue: 0,
    deadband: 0,
    isEnabled: true,
    notifyEmail: false,
  });
  const [saving, setSaving] = useState(false);
  const [err, setErr] = useState<string | null>(null);

  const save = async () => {
    if (!form.tagId?.trim()) {
      setErr("Etiket seçilmelidir.");
      return;
    }
    setSaving(true);
    setErr(null);
    try {
      await saveAlarmRule({
        ...form,
        name: form.name?.trim() || `${form.tagId} ${form.alarmType}`,
      });
      onSaved();
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Kural kaydedilemedi");
    } finally {
      setSaving(false);
    }
  };

  const input =
    "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600";

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-md max-h-[90vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white">New Alarm Rule</h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white">
            <X size={16} />
          </button>
        </div>

        <div className="p-4 space-y-3">
          {err && (
            <div className="px-3 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-xs">
              {err}
            </div>
          )}

          <label className="block text-sm">
            <span className="text-gray-400 text-xs">Tag</span>
            <input
              className={`${input} font-mono mt-1`}
              list="alarm-rule-tags"
              value={form.tagId ?? ""}
              onChange={(e) => setForm({ ...form, tagId: e.target.value })}
              placeholder="ns=3;s=FastUInt1"
            />
            <datalist id="alarm-rule-tags">
              {tags.map((t) => (
                <option key={t.tagId} value={t.tagId}>
                  {t.name || t.tagId}
                </option>
              ))}
            </datalist>
          </label>

          <label className="block text-sm">
            <span className="text-gray-400 text-xs">Name (optional)</span>
            <input
              className={`${input} mt-1`}
              value={form.name ?? ""}
              onChange={(e) => setForm({ ...form, name: e.target.value })}
            />
          </label>

          <div className="grid grid-cols-2 gap-3">
            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Alarm type</span>
              <select
                className={`${input} mt-1`}
                value={form.alarmType}
                onChange={(e) =>
                  setForm({ ...form, alarmType: e.target.value as AlarmType })
                }
              >
                {["HighHigh", "High", "Low", "LowLow", "DigitalMatch"].map(
                  (t) => (
                    <option key={t} value={t}>
                      {t}
                    </option>
                  ),
                )}
              </select>
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Severity</span>
              <select
                className={`${input} mt-1`}
                value={form.severity}
                onChange={(e) =>
                  setForm({
                    ...form,
                    severity: e.target.value as AlarmSeverity,
                  })
                }
              >
                {["Info", "Warning", "Critical"].map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Threshold</span>
              <input
                type="number"
                className={`${input} mt-1`}
                value={form.thresholdValue ?? 0}
                onChange={(e) =>
                  setForm({
                    ...form,
                    thresholdValue: Number(e.target.value) || 0,
                  })
                }
              />
            </label>

            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Deadband</span>
              <input
                type="number"
                className={`${input} mt-1`}
                value={form.deadband ?? 0}
                onChange={(e) =>
                  setForm({ ...form, deadband: Number(e.target.value) || 0 })
                }
              />
            </label>
          </div>

          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.isEnabled ?? true}
              onChange={(e) =>
                setForm({ ...form, isEnabled: e.target.checked })
              }
              className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
            />
            Enabled
          </label>

          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.notifyEmail ?? false}
              onChange={(e) =>
                setForm({ ...form, notifyEmail: e.target.checked })
              }
              className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
            />
            Send email notification (requires SMTP configured in Settings)
          </label>

          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.autoCreateWorkOrder ?? false}
              onChange={(e) =>
                setForm({ ...form, autoCreateWorkOrder: e.target.checked })
              }
              className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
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
            className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
          >
            {saving && <Loader2 size={12} className="animate-spin" />} Save Rule
          </button>
        </div>
      </div>
    </div>
  );
}
