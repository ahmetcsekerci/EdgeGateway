import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  LineChart,
  Line,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  ResponsiveContainer,
  Brush,
} from "recharts";
import {
  Activity,
  Wifi,
  WifiOff,
  Search,
  X,
  Radio,
  Clock,
  Download,
  Save,
  Trash2,
  Loader2,
  ChevronRight,
} from "lucide-react";
import { getTags } from "@/api/client";
import { getTrend } from "@/api/scada";
import type { TagDefinition } from "@/api/types";
import { telemetryStore } from "@/telemetry/TelemetryStore";
import { useTelemetryConnected } from "@/telemetry/useTelemetry";

// ─────────────────────────────────────────── constants

const MAX_TAGS = 10;
const LIVE_WINDOW_MS = 5 * 60_000; // rolling 5-minute live window
const MAX_LIVE_POINTS = 600;
const PRESET_KEY = "edgegateway_trend_presets";

const COLORS = [
  "#22d3ee", // cyan
  "#f97316", // orange
  "#22c55e", // green
  "#e11d48", // rose
  "#a855f7", // purple
  "#facc15", // yellow
  "#3b82f6", // blue
  "#ec4899", // pink
  "#14b8a6", // teal
  "#f43f5e", // red
];

type Mode = "live" | "historical";

interface SelectedTag {
  tagId: string;
  name: string;
  color: string;
}

interface Preset {
  name: string;
  tags: SelectedTag[];
}

interface Point {
  ts: number;
  value: number;
}

// ─────────────────────────────────────────── helpers

const pad = (n: number) => String(n).padStart(2, "0");

/** Date → value for <input type="datetime-local">. */
function toLocalInput(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(
    d.getHours(),
  )}:${pad(d.getMinutes())}`;
}

function fileStamp(): string {
  return new Date().toISOString().slice(0, 19).replace(/[:T]/g, "");
}

function shortTag(tagId: string): string {
  const eq = tagId.lastIndexOf("=");
  return eq >= 0 && eq < tagId.length - 1 ? tagId.slice(eq + 1) : tagId;
}

// ─────────────────────────────────────────── component

export default function LivePage() {
  const connected = useTelemetryConnected();

  const [allTags, setAllTags] = useState<TagDefinition[]>([]);
  const [search, setSearch] = useState("");
  const [selected, setSelected] = useState<SelectedTag[]>([]);
  const [notice, setNotice] = useState<string | null>(null);

  const [mode, setMode] = useState<Mode>("live");

  // Historical query state
  const now = useMemo(() => new Date(), []);
  const [histFrom, setHistFrom] = useState(() =>
    toLocalInput(new Date(now.getTime() - 60 * 60_000)),
  );
  const [histTo, setHistTo] = useState(() => toLocalInput(now));
  const [histSeries, setHistSeries] = useState<
    { tagId: string; points: { timestamp: string; value: number }[] }[]
  >([]);
  const [histLoading, setHistLoading] = useState(false);
  const [histErr, setHistErr] = useState<string | null>(null);

  // Y-axis scaling
  const [yMode, setYMode] = useState<"auto" | "manual">("auto");
  const [yMin, setYMin] = useState("");
  const [yMax, setYMax] = useState("");

  // Presets
  const [presets, setPresets] = useState<Preset[]>([]);
  const [presetName, setPresetName] = useState("");

  // Live ring buffer (kept in a ref; a 1s tick flushes it to the chart).
  const bufferRef = useRef<Map<string, Point[]>>(new Map());
  const [liveTick, setLiveTick] = useState(0);

  const selectedKey = selected.map((s) => s.tagId).join("|");

  // ---- load tags + presets ----
  useEffect(() => {
    getTags()
      .then(setAllTags)
      .catch(() => setNotice("Failed to load tag list."));
    try {
      const raw = localStorage.getItem(PRESET_KEY);
      if (raw) setPresets(JSON.parse(raw) as Preset[]);
    } catch {
      /* ignore corrupt presets */
    }
  }, []);

  const pushPoint = useCallback((tagId: string, value: number, ts: number) => {
    const arr = bufferRef.current.get(tagId) ?? [];
    const cutoff = ts - LIVE_WINDOW_MS;
    const next = [...arr, { ts, value }]
      .filter((p) => p.ts >= cutoff)
      .slice(-MAX_LIVE_POINTS);
    bufferRef.current.set(tagId, next);
  }, []);

  // ---- live subscription (per selected tag) ----
  useEffect(() => {
    if (mode !== "live" || selected.length === 0) return;

    const unsubs = selected.map((t) => {
      // Seed with the last known value so the line isn't empty on subscribe.
      const cur = telemetryStore.getValue(t.tagId);
      if (cur) pushPoint(t.tagId, cur.value, Date.now());
      return telemetryStore.subscribeTag(t.tagId, (tv) =>
        pushPoint(t.tagId, tv.value, Date.now()),
      );
    });

    return () => unsubs.forEach((u) => u());
  }, [mode, selectedKey, pushPoint]); // eslint-disable-line react-hooks/exhaustive-deps

  // ---- 1s flush → re-render while live ----
  useEffect(() => {
    if (mode !== "live") return;
    const iv = setInterval(() => setLiveTick((t) => t + 1), 1000);
    return () => clearInterval(iv);
  }, [mode]);

  useEffect(() => {
    if (!notice) return;
    const t = setTimeout(() => setNotice(null), 3000);
    return () => clearTimeout(t);
  }, [notice]);

  // ---- per-series point arrays (live buffer or historical query) ----
  const seriesData = useMemo(() => {
    void liveTick;
    const liveCutoff = Date.now() - LIVE_WINDOW_MS;
    return selected.map((t) => {
      let points: Point[];
      if (mode === "live") {
        points = (bufferRef.current.get(t.tagId) ?? []).filter(
          (p) => p.ts >= liveCutoff,
        );
      } else {
        const s = histSeries.find((x) => x.tagId === t.tagId);
        points = (s?.points ?? []).map((p) => ({
          ts: new Date(p.timestamp).getTime(),
          value: p.value,
        }));
      }
      return { tag: t, points };
    });
  }, [selected, mode, liveTick, histSeries]);

  // ---- merged rows for Recharts ----
  const chartRows = useMemo(() => {
    const map = new Map<number, Record<string, number>>();
    seriesData.forEach((sd, i) => {
      for (const p of sd.points) {
        let row = map.get(p.ts);
        if (!row) {
          row = {};
          map.set(p.ts, row);
        }
        row[`v${i}`] = p.value;
      }
    });
    return Array.from(map.entries())
      .sort((a, b) => a[0] - b[0])
      .map(([ts, vals]) => ({ ts, ...vals }));
  }, [seriesData]);

  // ---- legend stats over the active window ----
  const legend = useMemo(
    () =>
      seriesData.map((sd) => {
        const vals = sd.points.map((p) => p.value);
        const n = vals.length;
        return {
          tag: sd.tag,
          count: n,
          cur: n ? vals[n - 1] : null,
          min: n ? Math.min(...vals) : null,
          max: n ? Math.max(...vals) : null,
          avg: n ? vals.reduce((a, b) => a + b, 0) / n : null,
        };
      }),
    [seriesData],
  );

  // ---- Y domain ----
  const yDomain = useMemo<[number | string, number | string]>(() => {
    if (yMode === "manual") {
      const lo = yMin.trim() === "" ? "auto" : Number(yMin);
      const hi = yMax.trim() === "" ? "auto" : Number(yMax);
      return [
        Number.isFinite(lo as number) ? (lo as number) : "auto",
        Number.isFinite(hi as number) ? (hi as number) : "auto",
      ];
    }
    let min = Infinity;
    let max = -Infinity;
    for (const sd of seriesData)
      for (const p of sd.points) {
        if (p.value < min) min = p.value;
        if (p.value > max) max = p.value;
      }
    if (!isFinite(min) || !isFinite(max)) return [0, 1];
    if (min === max) return [min - 1, max + 1];
    const p = (max - min) * 0.1;
    return [min - p, max + p];
  }, [yMode, yMin, yMax, seriesData]);

  // ---- selection ----
  const selectedIds = useMemo(
    () => new Set(selected.map((s) => s.tagId)),
    [selected],
  );

  const toggleTag = (t: TagDefinition) => {
    setSelected((prev) => {
      if (prev.some((p) => p.tagId === t.tagId)) {
        bufferRef.current.delete(t.tagId);
        return prev.filter((p) => p.tagId !== t.tagId);
      }
      if (prev.length >= MAX_TAGS) {
        setNotice(`Maximum ${MAX_TAGS} tags can be plotted at once.`);
        return prev;
      }
      const used = new Set(prev.map((p) => p.color));
      const color = COLORS.find((c) => !used.has(c)) ?? COLORS[prev.length % COLORS.length];
      return [...prev, { tagId: t.tagId, name: t.name || t.tagId, color }];
    });
  };

  const removeTag = (tagId: string) => {
    bufferRef.current.delete(tagId);
    setSelected((prev) => prev.filter((p) => p.tagId !== tagId));
  };

  const setColor = (tagId: string, color: string) =>
    setSelected((prev) =>
      prev.map((p) => (p.tagId === tagId ? { ...p, color } : p)),
    );

  const clearAll = () => {
    bufferRef.current.clear();
    setSelected([]);
  };

  // ---- historical query ----
  /** Belirtilen [from, to] aralığı için geçmiş sorgusunu çalıştırır. */
  const runHistory = useCallback(
    async (from: Date, to: Date) => {
      if (selected.length === 0) {
        setNotice("Select at least one tag first.");
        return;
      }
      if (!(from < to)) {
        setHistErr("Start must be before end.");
        return;
      }
      setHistLoading(true);
      setHistErr(null);
      try {
        const resp = await getTrend(
          selected.map((s) => s.tagId),
          from.toISOString(),
          to.toISOString(),
          1000,
        );
        setHistSeries(
          resp.series.map((s) => ({ tagId: s.tagId, points: s.points })),
        );
      } catch (e) {
        setHistErr(e instanceof Error ? e.message : "History query failed");
      } finally {
        setHistLoading(false);
      }
    },
    [selected],
  );

  const queryHistory = useCallback(
    () => runHistory(new Date(histFrom), new Date(histTo)),
    [runHistory, histFrom, histTo],
  );

  /** Hızlı aralık: son N ms. Tarih girişlerini de günceller. */
  const quickRange = useCallback(
    (ms: number) => {
      const to = new Date();
      const from = new Date(to.getTime() - ms);
      setHistFrom(toLocalInput(from));
      setHistTo(toLocalInput(to));
      return runHistory(from, to);
    },
    [runHistory],
  );

  // ---- export ----
  const exportRows = useCallback(
    () =>
      seriesData.flatMap((sd) =>
        sd.points.map((p) => ({
          tagId: sd.tag.tagId,
          name: sd.tag.name,
          timestamp: new Date(p.ts).toISOString(),
          value: p.value,
        })),
      ),
    [seriesData],
  );

  const exportCsv = () => {
    const rows = exportRows();
    if (rows.length === 0) {
      setNotice("Nothing to export yet.");
      return;
    }
    const lines = [
      "tagId,name,timestamp,value",
      ...rows.map(
        (r) =>
          `"${r.tagId}","${r.name.replace(/"/g, '""')}",${r.timestamp},${r.value}`,
      ),
    ];
    const blob = new Blob([lines.join("\n")], {
      type: "text/csv;charset=utf-8",
    });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `trend_${fileStamp()}.csv`;
    a.style.display = "none";
    document.body.appendChild(a);
    a.click();
    a.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 1_000);
  };

  const exportExcel = () => {
    const rows = exportRows();
    if (rows.length === 0) {
      setNotice("Nothing to export yet.");
      return;
    }

    // SpreadsheetML 2003 is understood natively by desktop Excel and keeps the
    // browser bundle free of a general-purpose spreadsheet parser/writer.
    const escapeXml = (value: string) =>
      value
        .replace(/&/g, "&amp;")
        .replace(/</g, "&lt;")
        .replace(/>/g, "&gt;")
        .replace(/"/g, "&quot;")
        .replace(/'/g, "&apos;");
    const stringCell = (value: string) =>
      `<Cell><Data ss:Type="String">${escapeXml(value)}</Data></Cell>`;
    const numberCell = (value: number) =>
      `<Cell><Data ss:Type="Number">${value}</Data></Cell>`;

    const header = ["tagId", "name", "timestamp", "value"]
      .map(stringCell)
      .join("");
    const body = rows
      .map(
        (row) =>
          `<Row>${stringCell(row.tagId)}${stringCell(row.name)}${stringCell(row.timestamp)}${numberCell(row.value)}</Row>`,
      )
      .join("");
    const xml = `<?xml version="1.0"?><?mso-application progid="Excel.Sheet"?><Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet" xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet"><Worksheet ss:Name="Trend"><Table><Row>${header}</Row>${body}</Table></Worksheet></Workbook>`;
    const blob = new Blob([xml], {
      type: "application/vnd.ms-excel;charset=utf-8",
    });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `trend_${fileStamp()}.xml`;
    a.click();
    URL.revokeObjectURL(url);
  };

  // ---- presets ----
  const persistPresets = (next: Preset[]) => {
    setPresets(next);
    localStorage.setItem(PRESET_KEY, JSON.stringify(next));
  };

  const savePreset = () => {
    const name = presetName.trim();
    if (!name) {
      setNotice("Enter a preset name.");
      return;
    }
    if (selected.length === 0) {
      setNotice("Select tags before saving a preset.");
      return;
    }
    persistPresets([...presets.filter((p) => p.name !== name), { name, tags: selected }]);
    setPresetName("");
    setNotice(`Preset "${name}" saved.`);
  };

  const loadPreset = (p: Preset) => {
    bufferRef.current.clear();
    // Drop any tags that no longer exist, cap at MAX_TAGS.
    const known = new Set(allTags.map((t) => t.tagId));
    setSelected(p.tags.filter((t) => known.has(t.tagId)).slice(0, MAX_TAGS));
  };

  const deletePreset = (name: string) =>
    persistPresets(presets.filter((p) => p.name !== name));

  // ---- filtered tag list ----
  const filteredTags = useMemo(() => {
    const q = search.trim().toLowerCase();
    const list = q
      ? allTags.filter(
          (t) =>
            t.tagId.toLowerCase().includes(q) ||
            (t.name || "").toLowerCase().includes(q),
        )
      : allTags;
    return list.slice(0, 300); // guard against rendering 500+ rows at once
  }, [allTags, search]);

  // ─────────────────────────────────────────── render

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Activity size={20} className="text-industrial-500" />
          Historian &amp; Trend Workspace
        </h2>
        <div className="flex items-center gap-2 text-xs">
          {connected ? (
            <span className="flex items-center gap-1 text-green-400">
              <Wifi size={12} /> Live
            </span>
          ) : (
            <span className="flex items-center gap-1 text-red-400">
              <WifiOff size={12} /> Disconnected
            </span>
          )}
        </div>
      </div>

      {notice && (
        <div className="px-4 py-2 rounded bg-amber-900/30 border border-amber-800 text-amber-200 text-sm">
          {notice}
        </div>
      )}

      <div className="flex flex-col lg:flex-row gap-4">
        {/* ───────── Left: Tag selector ───────── */}
        <aside className="lg:w-72 shrink-0 bg-gray-900 border border-gray-800 rounded-lg flex flex-col max-h-[70vh]">
          <div className="px-3 py-2.5 border-b border-gray-800">
            <div className="flex items-center justify-between mb-2">
              <span className="text-xs font-semibold text-gray-300 uppercase tracking-wider">
                Tags
              </span>
              <span
                className={`text-xs ${
                  selected.length >= MAX_TAGS ? "text-amber-400" : "text-gray-500"
                }`}
              >
                {selected.length}/{MAX_TAGS}
              </span>
            </div>
            <div className="relative">
              <Search
                size={13}
                className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
              />
              <input
                type="text"
                placeholder="Search tags…"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                className="pl-8 pr-2 py-1.5 w-full rounded bg-gray-950 border border-gray-700 text-xs text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600"
              />
            </div>
          </div>

          <div className="overflow-y-auto flex-1">
            {filteredTags.length === 0 ? (
              <div className="px-3 py-6 text-center text-xs text-gray-600">
                No tags match.
              </div>
            ) : (
              filteredTags.map((t) => {
                const isSel = selectedIds.has(t.tagId);
                const color = selected.find((s) => s.tagId === t.tagId)?.color;
                return (
                  <button
                    key={t.tagId}
                    onClick={() => toggleTag(t)}
                    className={`w-full flex items-center gap-2 px-3 py-1.5 text-left text-xs border-l-2 transition-colors ${
                      isSel
                        ? "bg-industrial-600/10 border-industrial-500"
                        : "border-transparent hover:bg-gray-800/50"
                    }`}
                  >
                    <span
                      className="w-3 h-3 rounded-sm shrink-0 border border-gray-600"
                      style={{ background: isSel ? color : "transparent" }}
                    />
                    <span className="flex-1 min-w-0">
                      <span className="block text-gray-200 truncate">
                        {t.name || shortTag(t.tagId)}
                      </span>
                      <span className="block text-gray-600 font-mono truncate">
                        {t.tagId}
                      </span>
                    </span>
                  </button>
                );
              })
            )}
          </div>

          {/* Presets */}
          <div className="border-t border-gray-800 p-3 space-y-2">
            <div className="flex items-center gap-1.5">
              <input
                type="text"
                placeholder="Preset name…"
                value={presetName}
                onChange={(e) => setPresetName(e.target.value)}
                className="flex-1 min-w-0 px-2 py-1 rounded bg-gray-950 border border-gray-700 text-xs text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600"
              />
              <button
                onClick={savePreset}
                title="Save current selection as preset"
                className="p-1.5 rounded bg-industrial-600 text-white hover:bg-industrial-500"
              >
                <Save size={13} />
              </button>
            </div>
            {presets.length > 0 && (
              <div className="space-y-1 max-h-28 overflow-y-auto">
                {presets.map((p) => (
                  <div
                    key={p.name}
                    className="flex items-center gap-1 text-xs group"
                  >
                    <button
                      onClick={() => loadPreset(p)}
                      className="flex-1 min-w-0 flex items-center gap-1 px-2 py-1 rounded bg-gray-800 text-gray-300 hover:bg-gray-700 text-left"
                    >
                      <ChevronRight size={11} className="shrink-0" />
                      <span className="truncate">{p.name}</span>
                      <span className="text-gray-600 ml-auto shrink-0">
                        {p.tags.length}
                      </span>
                    </button>
                    <button
                      onClick={() => deletePreset(p.name)}
                      title="Delete preset"
                      className="p-1 rounded text-gray-500 hover:text-red-400 hover:bg-red-900/30"
                    >
                      <Trash2 size={12} />
                    </button>
                  </div>
                ))}
              </div>
            )}
          </div>
        </aside>

        {/* ───────── Right: Trend canvas + controls ───────── */}
        <section className="flex-1 min-w-0 space-y-4">
          {/* Toolbar */}
          <div className="bg-gray-900 border border-gray-800 rounded-lg p-3 space-y-3">
            <div className="flex items-center justify-between flex-wrap gap-3">
              {/* Mode toggle */}
              <div className="flex rounded-md overflow-hidden border border-gray-700">
                <button
                  onClick={() => setMode("live")}
                  className={`flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium ${
                    mode === "live"
                      ? "bg-industrial-600 text-white"
                      : "bg-gray-900 text-gray-400 hover:text-gray-200"
                  }`}
                >
                  <Radio size={13} /> Live Stream
                </button>
                <button
                  onClick={() => setMode("historical")}
                  className={`flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium ${
                    mode === "historical"
                      ? "bg-industrial-600 text-white"
                      : "bg-gray-900 text-gray-400 hover:text-gray-200"
                  }`}
                >
                  <Clock size={13} /> Historical
                </button>
              </div>

              {/* Export */}
              <div className="flex items-center gap-2">
                <button
                  onClick={exportCsv}
                  className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
                >
                  <Download size={13} /> CSV
                </button>
                <button
                  onClick={exportExcel}
                  className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
                >
                  <Download size={13} /> Excel
                </button>
              </div>
            </div>

            {/* Historical date range */}
            {mode === "historical" && (
              <div className="flex items-end gap-3 flex-wrap pt-1">
                <label className="text-xs text-gray-400">
                  <span className="block mb-1">Start</span>
                  <input
                    type="datetime-local"
                    value={histFrom}
                    onChange={(e) => setHistFrom(e.target.value)}
                    className="px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
                  />
                </label>
                <label className="text-xs text-gray-400">
                  <span className="block mb-1">End</span>
                  <input
                    type="datetime-local"
                    value={histTo}
                    onChange={(e) => setHistTo(e.target.value)}
                    className="px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
                  />
                </label>
                <button
                  onClick={queryHistory}
                  disabled={histLoading}
                  className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
                >
                  {histLoading && <Loader2 size={12} className="animate-spin" />}
                  Query History
                </button>

                {/* Hızlı aralıklar — son 1s / 24s / 7g */}
                <div className="flex items-end gap-1.5">
                  {([["1h", 3_600_000], ["24h", 86_400_000], ["7d", 604_800_000]] as const).map(
                    ([label, ms]) => (
                      <button
                        key={label}
                        onClick={() => quickRange(ms)}
                        disabled={histLoading}
                        title={`Last ${label}`}
                        className="px-2.5 py-1.5 rounded text-xs bg-gray-800 text-gray-300 border border-gray-700 hover:bg-gray-700 disabled:opacity-50"
                      >
                        {label}
                      </button>
                    ),
                  )}
                </div>

                {histErr && <span className="text-xs text-red-400">{histErr}</span>}
              </div>
            )}

            {/* Y-axis scaling */}
            <div className="flex items-center gap-3 flex-wrap pt-1 border-t border-gray-800/70">
              <span className="text-xs text-gray-500 pt-2">Y-Axis:</span>
              <div className="flex rounded-md overflow-hidden border border-gray-700 mt-1">
                <button
                  onClick={() => setYMode("auto")}
                  className={`px-2.5 py-1 text-xs ${
                    yMode === "auto"
                      ? "bg-gray-700 text-white"
                      : "bg-gray-900 text-gray-400 hover:text-gray-200"
                  }`}
                >
                  Auto
                </button>
                <button
                  onClick={() => setYMode("manual")}
                  className={`px-2.5 py-1 text-xs ${
                    yMode === "manual"
                      ? "bg-gray-700 text-white"
                      : "bg-gray-900 text-gray-400 hover:text-gray-200"
                  }`}
                >
                  Manual
                </button>
              </div>
              {yMode === "manual" && (
                <div className="flex items-center gap-2 mt-1">
                  <input
                    type="number"
                    placeholder="Y-Min"
                    value={yMin}
                    onChange={(e) => setYMin(e.target.value)}
                    className="w-24 px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
                  />
                  <input
                    type="number"
                    placeholder="Y-Max"
                    value={yMax}
                    onChange={(e) => setYMax(e.target.value)}
                    className="w-24 px-2 py-1 rounded bg-gray-950 border border-gray-700 text-gray-200 text-xs focus:outline-none focus:border-industrial-600"
                  />
                </div>
              )}
            </div>
          </div>

          {/* Chart */}
          <div className="bg-gray-900 border border-gray-800 rounded-lg p-3">
            <div className="h-80">
              {selected.length === 0 ? (
                <div className="h-full flex flex-col items-center justify-center text-gray-600 text-sm gap-2">
                  <Activity size={28} className="opacity-40" />
                  Select tags from the left to plot a trend.
                </div>
              ) : chartRows.length === 0 ? (
                <div className="h-full flex items-center justify-center text-gray-500 text-sm">
                  {mode === "live"
                    ? "Waiting for live values…"
                    : "No data in range — run Query History."}
                </div>
              ) : (
                <ResponsiveContainer width="100%" height="100%">
                  <LineChart
                    data={chartRows}
                    margin={{ top: 6, right: 12, left: 0, bottom: 0 }}
                  >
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
                          second: mode === "live" ? "2-digit" : undefined,
                        })
                      }
                      axisLine={false}
                      tickLine={false}
                    />
                    <YAxis
                      domain={yDomain}
                      allowDataOverflow={yMode === "manual"}
                      tick={{ fontSize: 10, fill: "#64748b" }}
                      tickFormatter={(v: number) => v.toFixed(1)}
                      axisLine={false}
                      tickLine={false}
                      width={48}
                    />
                    <Tooltip
                      cursor={{ stroke: "#64748b", strokeDasharray: "4 4" }}
                      contentStyle={{
                        background: "#0f172a",
                        border: "1px solid #334155",
                        borderRadius: 6,
                        fontSize: 12,
                      }}
                      labelFormatter={(ts) =>
                        new Date(Number(ts)).toLocaleString()
                      }
                      formatter={(v, _n, item) => [
                        Number(v).toFixed(3),
                        legend[Number((item?.dataKey as string)?.slice(1))]?.tag
                          .name ?? "value",
                      ]}
                    />
                    {selected.map((t, i) => (
                      <Line
                        key={t.tagId}
                        type="monotone"
                        dataKey={`v${i}`}
                        name={t.name}
                        stroke={t.color}
                        strokeWidth={1.7}
                        dot={false}
                        activeDot={{ r: 3, strokeWidth: 0 }}
                        isAnimationActive={false}
                        connectNulls
                      />
                    ))}
                    {/* Sürükle-yakınlaştır/kaydır (brush) — geçmiş modda gösterilir. */}
                    {mode === "historical" && chartRows.length > 1 && (
                      <Brush
                        dataKey="ts"
                        height={22}
                        stroke="#475569"
                        fill="#0b1220"
                        travellerWidth={8}
                        tickFormatter={(ts: number) =>
                          new Date(ts).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
                        }
                      />
                    )}
                  </LineChart>
                </ResponsiveContainer>
              )}
            </div>
          </div>

          {/* Legend / stats */}
          {selected.length > 0 && (
            <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
              <div className="flex items-center justify-between px-4 py-2 border-b border-gray-800">
                <span className="text-xs font-semibold text-gray-300 uppercase tracking-wider">
                  Active Tags
                </span>
                <button
                  onClick={clearAll}
                  className="text-xs text-gray-500 hover:text-red-400"
                >
                  Clear all
                </button>
              </div>
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead className="bg-gray-950 text-gray-500 text-left text-xs">
                    <tr>
                      <th className="px-4 py-2 font-medium">Tag</th>
                      <th className="px-3 py-2 font-medium text-right">Current</th>
                      <th className="px-3 py-2 font-medium text-right">Min</th>
                      <th className="px-3 py-2 font-medium text-right">Max</th>
                      <th className="px-3 py-2 font-medium text-right">Avg</th>
                      <th className="px-3 py-2 font-medium text-right">Pts</th>
                      <th className="px-3 py-2 font-medium w-8"></th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-gray-800">
                    {legend.map((row) => (
                      <tr key={row.tag.tagId} className="hover:bg-gray-800/40">
                        <td className="px-4 py-2">
                          <div className="flex items-center gap-2 min-w-0">
                            <input
                              type="color"
                              value={row.tag.color}
                              onChange={(e) =>
                                setColor(row.tag.tagId, e.target.value)
                              }
                              title="Line color"
                              className="w-5 h-5 rounded cursor-pointer bg-transparent border-0 p-0 shrink-0"
                            />
                            <span className="min-w-0">
                              <span className="block text-gray-200 truncate max-w-[16rem]">
                                {row.tag.name}
                              </span>
                              <span className="block text-gray-600 font-mono text-xs truncate max-w-[16rem]">
                                {row.tag.tagId}
                              </span>
                            </span>
                          </div>
                        </td>
                        <td className="px-3 py-2 text-right text-white tabular-nums">
                          {row.cur != null ? row.cur.toFixed(3) : "—"}
                        </td>
                        <td className="px-3 py-2 text-right text-gray-400 tabular-nums">
                          {row.min != null ? row.min.toFixed(3) : "—"}
                        </td>
                        <td className="px-3 py-2 text-right text-gray-400 tabular-nums">
                          {row.max != null ? row.max.toFixed(3) : "—"}
                        </td>
                        <td className="px-3 py-2 text-right text-gray-400 tabular-nums">
                          {row.avg != null ? row.avg.toFixed(3) : "—"}
                        </td>
                        <td className="px-3 py-2 text-right text-gray-600 tabular-nums">
                          {row.count}
                        </td>
                        <td className="px-3 py-2 text-right">
                          <button
                            onClick={() => removeTag(row.tag.tagId)}
                            title="Remove"
                            className="p-1 rounded text-gray-500 hover:text-red-400 hover:bg-red-900/30"
                          >
                            <X size={13} />
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </section>
      </div>
    </div>
  );
}
