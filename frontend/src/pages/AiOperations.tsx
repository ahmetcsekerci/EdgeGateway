import { useCallback, useEffect, useMemo, useRef, useState } from "react";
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
import {
  analyzeAnomaly,
  naturalLanguageQuery,
  alarmRationalization,
  type AnomalyAnalysis,
  type NlQueryResponse,
  type NlQueryRow,
  type AlarmRationalizationResponse,
} from "../api/ai";
import { getTags } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import { useTagValue } from "@/telemetry/useTelemetry";

// =====================================================
// AI Operations — Phase 4 (Anomaly, NL Query, Rationalization)
// Fully wired to real system data + DeepSeekClient.
// =====================================================

type TabId = "anomaly" | "nlquery" | "rationalization";

export default function AiOperations() {
  const [activeTab, setActiveTab] = useState<TabId>("anomaly");

  return (
    <div className="p-6 max-w-7xl mx-auto">
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-gray-900 dark:text-white">
          🤖 AI Operations
        </h1>
        <p className="mt-2 text-gray-600 dark:text-gray-400">
          Predictive analytics, natural language queries, and alarm
          intelligence — powered by live plant data.
        </p>
      </div>

      <div className="flex gap-1 mb-6 border-b border-gray-200 dark:border-gray-700">
        {(
          [
            ["anomaly", "📊 Anomaly Detection"],
            ["nlquery", "💬 Natural Language Query"],
            ["rationalization", "🚨 Alarm Rationalization"],
          ] as const
        ).map(([id, label]) => (
          <button
            key={id}
            onClick={() => setActiveTab(id)}
            className={`px-5 py-3 text-sm font-medium rounded-t-lg transition-colors ${
              activeTab === id
                ? "bg-blue-600 text-white shadow-sm"
                : "text-gray-600 dark:text-gray-400 hover:text-blue-600 dark:hover:text-blue-400"
            }`}
          >
            {label}
          </button>
        ))}
      </div>

      <div className="min-h-[400px]">
        {activeTab === "anomaly" && <AnomalyTab />}
        {activeTab === "nlquery" && <NaturalLanguageQueryTab />}
        {activeTab === "rationalization" && <RationalizationTab />}
      </div>
    </div>
  );
}

// ──────────────────────────────────────────
// Shared: searchable tag dropdown picker
// ──────────────────────────────────────────

function TagPicker({
  tags,
  value,
  onChange,
  loading,
}: {
  tags: TagDefinition[];
  value: string;
  onChange: (tagId: string) => void;
  loading: boolean;
}) {
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState(false);
  const boxRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const onDoc = (e: MouseEvent) => {
      if (boxRef.current && !boxRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener("mousedown", onDoc);
    return () => document.removeEventListener("mousedown", onDoc);
  }, []);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = q
      ? tags.filter(
          (t) =>
            t.tagId.toLowerCase().includes(q) ||
            (t.name ?? "").toLowerCase().includes(q),
        )
      : tags;
    return list.slice(0, 50);
  }, [tags, query]);

  return (
    <div className="relative" ref={boxRef}>
      <input
        type="text"
        value={open ? query : value}
        onChange={(e) => {
          setQuery(e.target.value);
          setOpen(true);
        }}
        onFocus={() => {
          setQuery("");
          setOpen(true);
        }}
        placeholder={loading ? "Loading tags…" : "Search & select a tag…"}
        disabled={loading}
        className="w-full px-3 py-2 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500 font-mono text-sm"
      />
      {open && (
        <div className="absolute z-20 mt-1 w-full max-h-64 overflow-y-auto rounded-lg border border-gray-200 dark:border-gray-600 bg-white dark:bg-gray-800 shadow-xl">
          {filtered.length === 0 ? (
            <div className="px-3 py-2 text-sm text-gray-500">No tags match.</div>
          ) : (
            filtered.map((t) => (
              <button
                key={t.tagId}
                onClick={() => {
                  onChange(t.tagId);
                  setOpen(false);
                }}
                className="w-full text-left px-3 py-2 hover:bg-blue-50 dark:hover:bg-blue-900/30 border-b border-gray-100 dark:border-gray-700 last:border-0"
              >
                <div className="font-mono text-xs text-gray-900 dark:text-gray-100">
                  {t.tagId}
                </div>
                {t.name && (
                  <div className="text-[11px] text-gray-500 dark:text-gray-400">
                    {t.name}
                    {t.unit ? ` · ${t.unit}` : ""}
                    {t.protocol ? ` · ${t.protocol}` : ""}
                  </div>
                )}
              </button>
            ))
          )}
        </div>
      )}
    </div>
  );
}

function useTags() {
  const [tags, setTags] = useState<TagDefinition[]>([]);
  const [loading, setLoading] = useState(true);
  useEffect(() => {
    getTags()
      .then((t) => setTags(t.filter((x) => !x.isCalculated)))
      .catch(() => setTags([]))
      .finally(() => setLoading(false));
  }, []);
  return { tags, loading };
}

// ──────────────────────────────────────────
// Tab 1: Anomaly Detection (history chart)
// ──────────────────────────────────────────

interface DotProps {
  cx?: number;
  cy?: number;
  payload?: { isAnomaly?: boolean; isWarning?: boolean };
}

function AnomalyDot(props: DotProps) {
  const { cx, cy, payload } = props;
  if (cx == null || cy == null) return <g />;
  if (payload?.isAnomaly)
    return (
      <circle cx={cx} cy={cy} r={4.5} fill="#ef4444" stroke="#fff" strokeWidth={1} />
    );
  if (payload?.isWarning)
    return <circle cx={cx} cy={cy} r={3} fill="#f59e0b" />;
  return <g />;
}

function AnomalyTab() {
  const { tags, loading: tagsLoading } = useTags();
  const [tagId, setTagId] = useState("");
  const [result, setResult] = useState<AnomalyAnalysis | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const analyze = useCallback(async () => {
    if (!tagId) {
      setError("Select a tag first.");
      return;
    }
    setLoading(true);
    setError(null);
    try {
      setResult(await analyzeAnomaly(tagId, 100));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Anomaly analysis failed.");
      setResult(null);
    } finally {
      setLoading(false);
    }
  }, [tagId]);

  const chartData = useMemo(
    () =>
      (result?.points ?? []).map((p, i) => ({
        i,
        ts: new Date(p.timestamp).getTime(),
        value: p.value,
        zScore: p.zScore,
        isAnomaly: p.isAnomaly,
        isWarning: p.isWarning,
      })),
    [result],
  );

  const bands = useMemo(() => {
    if (!result) return null;
    return {
      mean: result.mean,
      upper: result.mean + result.thresholdZ * result.stdDev,
      lower: result.mean - result.thresholdZ * result.stdDev,
    };
  }, [result]);

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Statistical Anomaly Detection
        </h2>
        <div className="grid grid-cols-1 md:grid-cols-[1fr_auto] gap-4 items-end">
          <div>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">
              Tag
            </label>
            <TagPicker
              tags={tags}
              value={tagId}
              onChange={setTagId}
              loading={tagsLoading}
            />
          </div>
          <button
            onClick={analyze}
            disabled={loading || !tagId}
            className="px-5 py-2 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 disabled:cursor-not-allowed transition-colors font-medium h-[42px]"
          >
            {loading ? "Analyzing…" : "Analyze Anomaly"}
          </button>
        </div>
        {error && (
          <div className="mt-4 p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {result && (
        <>
          {/* Stat tiles */}
          <div className="grid grid-cols-2 md:grid-cols-5 gap-4">
            <Stat label="Samples" value={result.sampleCount.toString()} />
            <Stat label="Mean" value={fmt(result.mean)} />
            <Stat label="Std Dev (σ)" value={fmt(result.stdDev)} />
            <Stat
              label="Anomalies"
              value={result.anomalyCount.toString()}
              highlight={result.anomalyCount > 0}
            />
            <Stat
              label="Warnings"
              value={result.warningCount.toString()}
            />
          </div>

          {/* Chart */}
          <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
            <div className="flex items-center justify-between mb-4">
              <h2 className="text-lg font-semibold text-gray-900 dark:text-white">
                Telemetry — anomalies highlighted in{" "}
                <span className="text-red-500">red</span>
              </h2>
              <span className="text-xs text-gray-500 dark:text-gray-400 font-mono">
                {result.tagId}
              </span>
            </div>
            {chartData.length < 2 ? (
              <p className="text-sm text-gray-500 dark:text-gray-400 py-8 text-center">
                Not enough stored telemetry to plot.
              </p>
            ) : (
              <div className="h-80">
                <ResponsiveContainer width="100%" height="100%">
                  <LineChart
                    data={chartData}
                    margin={{ top: 6, right: 16, left: 0, bottom: 0 }}
                  >
                    <CartesianGrid strokeDasharray="3 3" stroke="#334155" strokeOpacity={0.4} />
                    <XAxis
                      dataKey="ts"
                      type="number"
                      domain={["dataMin", "dataMax"]}
                      scale="time"
                      tick={{ fontSize: 10, fill: "#94a3b8" }}
                      tickFormatter={(ts: number) =>
                        new Date(ts).toLocaleTimeString([], {
                          hour: "2-digit",
                          minute: "2-digit",
                        })
                      }
                    />
                    <YAxis tick={{ fontSize: 10, fill: "#94a3b8" }} width={48} />
                    <Tooltip
                      contentStyle={{
                        background: "#0f172a",
                        border: "1px solid #334155",
                        borderRadius: 6,
                        fontSize: 12,
                      }}
                      labelFormatter={(ts) => new Date(Number(ts)).toLocaleString()}
                      formatter={(v, _n, item) => {
                        const z = (item?.payload as { zScore?: number })?.zScore;
                        return [`${Number(v).toFixed(2)}  (Z=${z ?? "—"})`, "value"];
                      }}
                    />
                    {bands && (
                      <>
                        <ReferenceLine
                          y={bands.mean}
                          stroke="#38bdf8"
                          strokeDasharray="4 4"
                          label={{ value: "mean", fontSize: 10, fill: "#38bdf8", position: "right" }}
                        />
                        <ReferenceLine y={bands.upper} stroke="#ef4444" strokeOpacity={0.5} strokeDasharray="2 4" />
                        <ReferenceLine y={bands.lower} stroke="#ef4444" strokeOpacity={0.5} strokeDasharray="2 4" />
                      </>
                    )}
                    <Line
                      type="monotone"
                      dataKey="value"
                      stroke="#3b82f6"
                      strokeWidth={1.6}
                      dot={<AnomalyDot />}
                      isAnimationActive={false}
                    />
                  </LineChart>
                </ResponsiveContainer>
              </div>
            )}
          </div>

          {/* AI explanation card */}
          <div className="bg-gradient-to-br from-blue-50 to-white dark:from-blue-900/20 dark:to-gray-800 rounded-lg border border-blue-200 dark:border-blue-800 p-6">
            <div className="flex items-center gap-2 mb-2">
              <span className="text-xl">🧠</span>
              <h3 className="text-md font-semibold text-gray-900 dark:text-white">
                AI Explanation
              </h3>
              <span className="ml-auto text-[11px] px-2 py-0.5 rounded-full bg-blue-100 dark:bg-blue-900/40 text-blue-700 dark:text-blue-300">
                engine: {result.engine}
              </span>
            </div>
            <p className="text-sm text-gray-700 dark:text-gray-300 leading-relaxed">
              {result.explanation}
            </p>
          </div>
        </>
      )}
    </div>
  );
}

// ──────────────────────────────────────────
// Tab 2: Natural Language Query
// ──────────────────────────────────────────

const PRESET_QUERIES = [
  "Which pumps are running above 80%?",
  "What is the temperature in Zone 3?",
  "List active alarms for Tank 1",
  "Show latest values for all Modbus tags",
];

function NaturalLanguageQueryTab() {
  const [question, setQuestion] = useState("");
  const [result, setResult] = useState<NlQueryResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = useCallback(async (q: string) => {
    if (!q.trim()) {
      setError("Please enter a question.");
      return;
    }
    setLoading(true);
    setError(null);
    try {
      setResult(await naturalLanguageQuery({ question: q.trim() }));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Query failed.");
      setResult(null);
    } finally {
      setLoading(false);
    }
  }, []);

  // Split rows into "value cards" (rows carrying a numeric value) and table rows.
  const { valueRows, tableRows } = useMemo(() => {
    const rows = result?.rows ?? [];
    const valueRows = rows.filter(
      (r) => typeof r.value === "number" && typeof r.tagId === "string",
    );
    return { valueRows, tableRows: valueRows.length > 0 ? [] : rows };
  }, [result]);

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Ask a Question About Your Plant
        </h2>
        <div className="flex gap-3 mb-4">
          <input
            type="text"
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
            onKeyDown={(e) => e.key === "Enter" && run(question)}
            placeholder='e.g. "Which pumps are running above 80%?"'
            className="flex-1 px-4 py-3 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500 text-base"
          />
          <button
            onClick={() => run(question)}
            disabled={loading}
            className="px-6 py-3 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 transition-colors font-medium"
          >
            {loading ? "Thinking…" : "Ask"}
          </button>
        </div>

        <div className="flex flex-wrap gap-2">
          {PRESET_QUERIES.map((q) => (
            <button
              key={q}
              onClick={() => {
                setQuestion(q);
                run(q);
              }}
              className="px-3 py-1.5 text-xs bg-gray-100 dark:bg-gray-700 text-gray-600 dark:text-gray-400 rounded-full hover:bg-blue-100 dark:hover:bg-blue-900/30 hover:text-blue-700 dark:hover:text-blue-400 transition-colors"
            >
              {q}
            </button>
          ))}
        </div>

        {error && (
          <div className="mt-4 p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {result && (
        <div className="space-y-4">
          <div className="flex items-center justify-between">
            <p className="text-sm text-gray-600 dark:text-gray-400 italic">
              Interpreted as: <span className="not-italic font-medium">{result.interpretedAs || result.question}</span>
            </p>
            <span className="text-xs text-gray-500 dark:text-gray-400">
              {result.rowCount} result{result.rowCount === 1 ? "" : "s"} · engine:{" "}
              {result.engine} · {result.elapsedMs}ms
            </span>
          </div>

          {result.rowCount === 0 && (
            <div className="p-4 bg-gray-50 dark:bg-gray-900 rounded-lg border border-gray-200 dark:border-gray-700 text-sm text-gray-600 dark:text-gray-400">
              No matching tags or telemetry for this question.
            </div>
          )}

          {/* Live value cards */}
          {valueRows.length > 0 && (
            <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-4">
              {valueRows.map((r, i) => (
                <LiveValueCard key={String(r.tagId) + i} row={r} />
              ))}
            </div>
          )}

          {/* Table for non-value rows (search results, stats, alarms) */}
          {tableRows.length > 0 && <RowTable rows={tableRows} />}
        </div>
      )}
    </div>
  );
}

function LiveValueCard({ row }: { row: NlQueryRow }) {
  const tagId = String(row.tagId);
  const name = row.name ? String(row.name) : "";
  const unit = row.unit ? String(row.unit) : "";
  const restValue = typeof row.value === "number" ? row.value : null;

  const live = useTagValue(tagId);
  const displayValue = live?.value ?? restValue;

  // Accumulate a small live sparkline from streamed values.
  const [spark, setSpark] = useState<number[]>(
    restValue != null ? [restValue] : [],
  );
  const lastTs = useRef(0);
  useEffect(() => {
    if (!live) return;
    const ts = new Date(live.timestamp).getTime();
    if (!Number.isFinite(ts) || ts <= lastTs.current) return;
    lastTs.current = ts;
    setSpark((prev) => [...prev, live.value].slice(-30));
  }, [live]);

  const quality = live ? (live.quality === 192 ? "Good" : "Bad") : null;

  return (
    <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-4">
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <div className="font-mono text-xs text-gray-500 dark:text-gray-400 truncate">
            {tagId}
          </div>
          {name && (
            <div className="text-sm font-medium text-gray-900 dark:text-white truncate">
              {name}
            </div>
          )}
        </div>
        {quality && (
          <span
            className={`shrink-0 text-[10px] px-1.5 py-0.5 rounded-full ${
              quality === "Good"
                ? "bg-green-100 dark:bg-green-900/40 text-green-700 dark:text-green-400"
                : "bg-red-100 dark:bg-red-900/40 text-red-700 dark:text-red-400"
            }`}
          >
            ● {quality}
          </span>
        )}
      </div>
      <div className="mt-2 flex items-end gap-1">
        <span className="text-2xl font-bold text-gray-900 dark:text-white tabular-nums">
          {displayValue != null ? displayValue.toFixed(2) : "—"}
        </span>
        {unit && (
          <span className="text-xs text-gray-500 dark:text-gray-400 mb-1">
            {unit}
          </span>
        )}
        {live && (
          <span className="ml-auto text-[10px] text-blue-500 mb-1 animate-pulse">
            live
          </span>
        )}
      </div>
      <Sparkline points={spark} />
    </div>
  );
}

function Sparkline({ points }: { points: number[] }) {
  if (points.length < 2) {
    return <div className="h-8 mt-2 text-[10px] text-gray-400">awaiting live trend…</div>;
  }
  const w = 200;
  const h = 32;
  const min = Math.min(...points);
  const max = Math.max(...points);
  const span = max - min || 1;
  const d = points
    .map((v, i) => {
      const x = (i / (points.length - 1)) * w;
      const y = h - ((v - min) / span) * h;
      return `${i === 0 ? "M" : "L"}${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(" ");
  return (
    <svg viewBox={`0 0 ${w} ${h}`} className="w-full h-8 mt-2" preserveAspectRatio="none">
      <path d={d} fill="none" stroke="#3b82f6" strokeWidth={1.5} />
    </svg>
  );
}

function RowTable({ rows }: { rows: NlQueryRow[] }) {
  const cols = Object.keys(rows[0]);
  return (
    <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 overflow-hidden">
      <div className="overflow-x-auto">
        <table className="min-w-full text-sm">
          <thead className="bg-gray-50 dark:bg-gray-900">
            <tr>
              {cols.map((c) => (
                <th
                  key={c}
                  className="px-3 py-2 text-left font-medium text-gray-600 dark:text-gray-400"
                >
                  {c}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row, i) => (
              <tr
                key={i}
                className="border-t border-gray-100 dark:border-gray-700"
              >
                {cols.map((c) => (
                  <td
                    key={c}
                    className="px-3 py-2 text-gray-900 dark:text-gray-100 font-mono text-xs"
                  >
                    {row[c] == null ? "—" : String(row[c])}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

// ──────────────────────────────────────────
// Tab 3: Alarm Rationalization
// ──────────────────────────────────────────

function RationalizationTab() {
  const [windowMinutes, setWindowMinutes] = useState(60);
  const [result, setResult] = useState<AlarmRationalizationResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const analyze = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setResult(await alarmRationalization({ windowMinutes }));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Rationalization failed.");
      setResult(null);
    } finally {
      setLoading(false);
    }
  }, [windowMinutes]);

  const clusters = useMemo(() => result?.clusters ?? [], [result]);
  const primary = clusters[0];
  // Secondary (cascading) alarms to suppress = related tags across clusters minus the primary root.
  const suppression = useMemo(() => {
    const out: { tagId: string; underRoot: string }[] = [];
    for (const c of clusters) {
      for (const tid of c.relatedTagIds) {
        if (tid !== c.rootTagId) out.push({ tagId: tid, underRoot: c.rootTagId });
      }
    }
    return out;
  }, [clusters]);
  const recovery = useMemo(
    () => Array.from(new Set(clusters.flatMap((c) => c.recommendedActions))),
    [clusters],
  );

  const sevColor = (s: number) =>
    s >= 8 ? "bg-red-600" : s >= 5 ? "bg-orange-500" : "bg-yellow-500";

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Alarm Flood Analysis &amp; Root Cause
        </h2>
        <div className="flex items-end gap-4">
          <div>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">
              Analysis Window
            </label>
            <select
              value={windowMinutes}
              onChange={(e) => setWindowMinutes(parseInt(e.target.value))}
              className="px-3 py-2 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500"
            >
              <option value={15}>Last 15 minutes</option>
              <option value={60}>Last 1 hour</option>
              <option value={360}>Last 6 hours</option>
              <option value={1440}>Last 24 hours</option>
              <option value={10080}>Last 7 days</option>
            </select>
          </div>
          <button
            onClick={analyze}
            disabled={loading}
            className="px-5 py-2 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 transition-colors font-medium"
          >
            {loading ? "Analyzing…" : "Run Analysis"}
          </button>
        </div>
        {error && (
          <div className="mt-4 p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {result && (
        <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6 space-y-6">
          <div className="flex items-center justify-between flex-wrap gap-2">
            <h2 className="text-lg font-semibold text-gray-900 dark:text-white">
              {result.title}
            </h2>
            <span className="text-sm text-gray-500 dark:text-gray-400">
              {result.totalEvents} events · {result.windowMinutes}min · engine:{" "}
              {result.engine}
            </span>
          </div>

          {result.totalEvents === 0 ? (
            <div className="p-4 bg-gray-50 dark:bg-gray-900 rounded-lg border border-gray-200 dark:border-gray-700 text-sm text-gray-600 dark:text-gray-400">
              {result.conclusion}
            </div>
          ) : (
            <>
              {/* 1. Root Cause Identification */}
              {primary && (
                <section>
                  <h3 className="text-md font-semibold text-red-700 dark:text-red-400 mb-2">
                    🔍 Root Cause — Primary Triggering Asset
                  </h3>
                  <div className="p-4 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg">
                    <div className="flex items-center gap-3 mb-1">
                      <span className="font-mono text-sm font-bold text-red-800 dark:text-red-300">
                        {primary.rootTagId}
                      </span>
                      <span
                        className={`px-2 py-0.5 rounded-full text-white text-xs font-bold ${sevColor(primary.severityScore)}`}
                      >
                        severity {primary.severityScore}/10
                      </span>
                    </div>
                    <p className="text-sm text-red-700 dark:text-red-400">
                      {primary.cause}
                    </p>
                  </div>
                </section>
              )}

              {/* 2. Alarm Flood Suppression Recommendations */}
              {suppression.length > 0 && (
                <section>
                  <h3 className="text-md font-semibold text-orange-700 dark:text-orange-400 mb-2">
                    📎 Suppress Secondary / Cascading Alarms
                  </h3>
                  <div className="space-y-2">
                    {suppression.map((s, i) => (
                      <div
                        key={i}
                        className="p-3 bg-orange-50 dark:bg-orange-900/20 border border-orange-200 dark:border-orange-800 rounded-lg flex items-center gap-3 text-sm"
                      >
                        <span className="font-mono text-orange-800 dark:text-orange-300">
                          {s.tagId}
                        </span>
                        <span className="text-orange-400">→ cascaded from</span>
                        <span className="font-mono text-orange-700 dark:text-orange-400">
                          {s.underRoot}
                        </span>
                      </div>
                    ))}
                  </div>
                </section>
              )}

              {/* 3. Actionable Recovery Steps */}
              {recovery.length > 0 && (
                <section>
                  <h3 className="text-md font-semibold text-blue-700 dark:text-blue-400 mb-2">
                    💡 Actionable Recovery Steps
                  </h3>
                  <ol className="space-y-1.5 list-decimal list-inside">
                    {recovery.map((r, i) => (
                      <li
                        key={i}
                        className="text-sm text-gray-700 dark:text-gray-300"
                      >
                        {r}
                      </li>
                    ))}
                  </ol>
                </section>
              )}

              {/* Executive conclusion */}
              <div className="p-4 bg-gray-50 dark:bg-gray-900 rounded-lg border border-gray-200 dark:border-gray-700">
                <p className="text-sm text-gray-700 dark:text-gray-300">
                  {result.conclusion}
                </p>
              </div>
            </>
          )}
        </div>
      )}
    </div>
  );
}

// ──────────────────────────────────────────
// Helpers
// ──────────────────────────────────────────

function fmt(n: number): string {
  if (!Number.isFinite(n)) return "—";
  return Math.abs(n) >= 1000 ? n.toFixed(0) : n.toFixed(3);
}

function Stat({
  label,
  value,
  highlight,
}: {
  label: string;
  value: string;
  highlight?: boolean;
}) {
  return (
    <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-4">
      <dt className="text-xs font-medium text-gray-500 dark:text-gray-400 uppercase tracking-wide">
        {label}
      </dt>
      <dd
        className={`mt-1 text-lg font-bold tabular-nums ${
          highlight
            ? "text-red-600 dark:text-red-400"
            : "text-gray-900 dark:text-white"
        }`}
      >
        {value}
      </dd>
    </div>
  );
}
