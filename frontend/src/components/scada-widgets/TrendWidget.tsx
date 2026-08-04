// =====================================================
// EdgeGateway — Production Trend Widget (Recharts)
//
// Features:
//  - Recharts-based rendering (no manual canvas)
//  - Zoom: brush select on bottom mini-chart
//  - Pan: drag on chart area
//  - Tooltip: crosshair + value readout
//  - Auto-refresh every 15s
//  - CSV export
//  - Loading / error / empty states
//  - Responsive container
// =====================================================

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Area,
  AreaChart,
  Brush,
  CartesianGrid,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import {
  Download,
  Loader2,
  TrendingDown,
  TrendingUp,
  WifiOff,
} from "lucide-react";
import { getTrend, type TrendResponse, type TrendSeries } from "@/api/scada";
import { type WidgetModel } from "./types";

// ──────────────────────────────────────────── Palette
const SERIES_COLORS = [
  "#22d3ee",
  "#f97316",
  "#22c55e",
  "#e11d48",
  "#a855f7",
  "#facc15",
  "#3b82f6",
  "#ec4899",
];

// ──────────────────────────────────────────── Time ranges
interface RangePreset {
  label: string;
  ms: number;
  bucket: "5s" | "30s" | "2m" | "10m" | "1h";
}
const RANGES: RangePreset[] = [
  { label: "15m", ms: 15 * 60_000, bucket: "5s" },
  { label: "1h", ms: 60 * 60_000, bucket: "30s" },
  { label: "6h", ms: 6 * 60 * 60_000, bucket: "2m" },
  { label: "24h", ms: 24 * 60 * 60_000, bucket: "10m" },
  { label: "7d", ms: 7 * 24 * 60 * 60_000, bucket: "1h" },
];

// ──────────────────────────────────────────── Prepare Recharts data

/** Merge multiple TrendSeries into Recharts-friendly [{ts, s1, s2, ...}, ...] */
function mergeSeries(
  series: TrendSeries[],
  from: string,
  to: string,
): {
  points: Array<Record<string, number | string>>;
  seriesMeta: Array<{
    tagId: string;
    color: string;
    last: number;
    min: number;
    max: number;
  }>;
} {
  if (!series || series.length === 0) return { points: [], seriesMeta: [] };

  // Build a map: timestamp (ms) → { tagKey: value }
  const map = new Map<number, Record<string, number>>();
  const seriesMeta: Array<{
    tagId: string;
    color: string;
    last: number;
    min: number;
    max: number;
  }> = [];

  series.forEach((s, i) => {
    const key = `s${i}`;
    seriesMeta.push({
      tagId: s.tagId,
      color: SERIES_COLORS[i % SERIES_COLORS.length],
      last: s.last,
      min: s.min,
      max: s.max,
    });
    for (const p of s.points) {
      const ts = new Date(p.timestamp).getTime();
      if (!map.has(ts)) map.set(ts, {});
      map.get(ts)![key] = p.value;
    }
  });

  // Add boundary timestamps so area chart fills from edge
  const t0 = new Date(from).getTime();
  const t1 = new Date(to).getTime();
  if (!map.has(t0)) map.set(t0, {});
  if (!map.has(t1)) map.set(t1, {});

  // Sort and convert to array
  const points = Array.from(map.entries())
    .sort((a, b) => a[0] - b[0])
    .map(([ts, vals]) => ({
      ts,
      time: new Date(ts).toLocaleTimeString([], {
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit",
      }),
      ...vals,
    }));

  return { points, seriesMeta };
}

// ──────────────────────────────────────────── Custom Tooltip

function ChartTooltip({
  active,
  payload,
  seriesMeta,
}: {
  active?: boolean;
  payload?: Array<{ dataKey: string; value: number; color: string }>;
  seriesMeta: Array<{ tagId: string; color: string }>;
}) {
  if (!active || !payload || payload.length === 0) return null;

  return (
    <div className="bg-slate-900 border border-slate-700 rounded px-3 py-2 shadow-xl pointer-events-none">
      {payload.map((entry, i) => {
        const meta = seriesMeta.find((_, idx) => `s${idx}` === entry.dataKey);
        return (
          <div key={i} className="flex items-center gap-2 text-xs">
            <span
              className="inline-block w-2.5 h-0.5 shrink-0"
              style={{ background: entry.color }}
            />
            <span
              className="text-slate-400 font-mono max-w-28 truncate"
              title={meta?.tagId}
            >
              {shortTag(meta?.tagId ?? entry.dataKey)}
            </span>
            <span className="text-white tabular-nums font-semibold ml-auto">
              {entry.value.toFixed(2)}
            </span>
          </div>
        );
      })}
    </div>
  );
}

// ──────────────────────────────────────────── Main Component

interface TrendWidgetProps {
  widget: WidgetModel;
}

export function TrendWidget({ widget }: TrendWidgetProps) {
  const tagIds = useMemo(
    () => widget.binding?.tagIds ?? [],
    [widget.binding?.tagIds],
  );

  const [rangeIdx, setRangeIdx] = useState(1); // default 1h
  const range = RANGES[rangeIdx];

  const [data, setData] = useState<TrendResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [stale, setStale] = useState(false);
  const [brushIndices, setBrushIndices] = useState<{
    startIndex: number;
    endIndex: number;
  } | null>(null);
  const lastFetchRef = useRef<number>(0);

  const fetchTrend = useCallback(async () => {
    if (tagIds.length === 0) {
      setData(null);
      setError(null);
      return;
    }
    const now = Date.now();
    // Prevent overlapping fetches within 2s
    if (now - lastFetchRef.current < 2000) return;
    lastFetchRef.current = now;

    setLoading(true);
    try {
      const to = new Date();
      const from = new Date(to.getTime() - range.ms);
      const result = await getTrend(
        tagIds,
        from.toISOString(),
        to.toISOString(),
        800,
      );
      setData(result);
      setError(null);
      setStale(false);
      setBrushIndices(null); // reset brush on new data
    } catch (e) {
      setError(e instanceof Error ? e.message : "Trend verisi alınamadı");
      setStale(true);
    } finally {
      setLoading(false);
    }
  }, [tagIds.join("|"), range.ms]); // eslint-disable-line react-hooks/exhaustive-deps

  // Initial fetch + auto-refresh
  useEffect(() => {
    fetchTrend();
    const iv = setInterval(() => {
      setStale(true); // mark as stale while fetching
      fetchTrend();
    }, 15_000);
    return () => clearInterval(iv);
  }, [fetchTrend]);

  // ── merge data ──
  const { points, seriesMeta } = useMemo(
    () => mergeSeries(data?.series ?? [], data?.from ?? "", data?.to ?? ""),
    [data],
  );

  // ── compute Y domain ──
  const yDomain = useMemo(() => {
    let min = Infinity;
    let max = -Infinity;
    for (const s of seriesMeta) {
      if (s.min < min) min = s.min;
      if (s.max > max) max = s.max;
    }
    if (!isFinite(min) || !isFinite(max)) return [0, 100] as [number, number];
    if (min === max) return [min - 1, max + 1] as [number, number];
    const pad = (max - min) * 0.1;
    return [min - pad, max + pad] as [number, number];
  }, [seriesMeta]);

  // ── export CSV ──
  const exportCsv = () => {
    if (!data) return;
    const lines = ["tagId,timestamp,value"];
    for (const s of data.series) {
      for (const p of s.points) {
        lines.push(`"${s.tagId}",${p.timestamp},${p.value}`);
      }
    }
    const blob = new Blob([lines.join("\n")], {
      type: "text/csv;charset=utf-8",
    });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `trend_${new Date().toISOString().slice(0, 19).replace(/[:T]/g, "")}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  // ── Empty state ──
  if (tagIds.length === 0) {
    return (
      <div className="w-full h-full flex flex-col bg-slate-900/60 border border-slate-800 rounded-lg overflow-hidden">
        <Header
          widget={widget}
          rangeIdx={rangeIdx}
          setRangeIdx={setRangeIdx}
          onRefresh={fetchTrend}
          onExport={exportCsv}
          hasData={false}
          refreshDisabled
        />
        <div className="flex-1 flex items-center justify-center text-xs text-slate-500">
          Trend için en az bir etiket seçin
        </div>
      </div>
    );
  }

  return (
    <div className="w-full h-full flex flex-col bg-slate-900/60 border border-slate-800 rounded-lg overflow-hidden">
      <Header
        widget={widget}
        rangeIdx={rangeIdx}
        setRangeIdx={setRangeIdx}
        onRefresh={fetchTrend}
        onExport={exportCsv}
        hasData={points.length > 0}
        refreshDisabled={loading}
        stale={stale}
        error={!!error}
      />

      {/* Legend */}
      <div className="flex items-center gap-3 px-3 py-1 shrink-0 overflow-x-auto">
        {seriesMeta.map((meta) => (
          <span
            key={meta.tagId}
            className="text-[10px] flex items-center gap-1 shrink-0"
          >
            <span
              className="inline-block w-2.5 h-0.5 rounded"
              style={{ background: meta.color }}
            />
            <span
              className="text-slate-400 font-mono max-w-24 truncate"
              title={meta.tagId}
            >
              {shortTag(meta.tagId)}
            </span>
            <span className="text-slate-300 tabular-nums font-semibold">
              {meta.last.toFixed(2)}
            </span>
          </span>
        ))}
      </div>

      {/* Chart */}
      <div className="flex-1 min-h-0 relative">
        {loading && points.length === 0 && (
          <div className="absolute inset-0 z-10 flex items-center justify-center bg-slate-900/40">
            <Loader2 size={18} className="animate-spin text-slate-400" />
          </div>
        )}

        {error && points.length === 0 && (
          <div className="absolute inset-0 z-10 flex items-center justify-center text-xs text-red-400 bg-slate-900/60 px-4 text-center">
            {error}
          </div>
        )}

        {!loading && !error && points.length === 0 && (
          <div className="absolute inset-0 z-10 flex items-center justify-center text-xs text-slate-500">
            Bu aralıkta geçmiş veri yok
          </div>
        )}

        {points.length > 0 && (
          <ResponsiveContainer width="100%" height="100%">
            <AreaChart
              data={points}
              margin={{ top: 4, right: 8, left: 0, bottom: 0 }}
              onMouseDown={() => {}}
            >
              <defs>
                {seriesMeta.map((meta, i) => (
                  <linearGradient
                    key={meta.tagId}
                    id={`grad-${i}`}
                    x1="0"
                    y1="0"
                    x2="0"
                    y2="1"
                  >
                    <stop
                      offset="0%"
                      stopColor={meta.color}
                      stopOpacity={0.35}
                    />
                    <stop
                      offset="100%"
                      stopColor={meta.color}
                      stopOpacity={0.02}
                    />
                  </linearGradient>
                ))}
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
                tick={{ fontSize: 9, fill: "#64748b" }}
                tickFormatter={(ts: number) =>
                  new Date(ts).toLocaleTimeString([], {
                    hour: "2-digit",
                    minute: "2-digit",
                  })
                }
                axisLine={false}
                tickLine={false}
                scale="time"
              />
              <YAxis
                domain={yDomain}
                tick={{ fontSize: 9, fill: "#64748b" }}
                tickFormatter={(v: number) => v.toFixed(1)}
                axisLine={false}
                tickLine={false}
                width={40}
              />
              <Tooltip
                content={<ChartTooltip seriesMeta={seriesMeta} />}
                cursor={{ stroke: "#64748b", strokeDasharray: "4 4" }}
              />

              {/* Zero reference line */}
              {yDomain[0] < 0 && yDomain[1] > 0 && (
                <ReferenceLine y={0} stroke="#475569" strokeDasharray="2 2" />
              )}

              {seriesMeta.map((meta, i) => (
                <Area
                  key={meta.tagId}
                  type="monotone"
                  dataKey={`s${i}`}
                  stroke={meta.color}
                  strokeWidth={1.6}
                  fill={`url(#grad-${i})`}
                  dot={false}
                  activeDot={{ r: 3, strokeWidth: 0 }}
                  isAnimationActive={false}
                />
              ))}

              {/* Brush for zoom/pan */}
              <Brush
                dataKey="ts"
                height={24}
                stroke="#334155"
                fill="#0f172a"
                tickFormatter={(ts: number) =>
                  new Date(ts).toLocaleTimeString([], {
                    hour: "2-digit",
                    minute: "2-digit",
                  })
                }
                startIndex={brushIndices?.startIndex ?? 0}
                endIndex={brushIndices?.endIndex ?? points.length - 1}
                onChange={(e) => {
                  if (
                    e &&
                    typeof e.startIndex === "number" &&
                    typeof e.endIndex === "number"
                  ) {
                    setBrushIndices({
                      startIndex: e.startIndex,
                      endIndex: e.endIndex,
                    });
                  }
                }}
              />
            </AreaChart>
          </ResponsiveContainer>
        )}
      </div>

      {/* Error overlay (non-blocking) */}
      {error && points.length > 0 && (
        <div className="text-[10px] text-red-400 px-2 py-0.5 bg-red-950/50 truncate shrink-0">
          Son güncelleme başarısız: {error}
        </div>
      )}
    </div>
  );
}

// ──────────────────────────────────────────── Header sub-component

function Header({
  widget,
  rangeIdx,
  setRangeIdx,
  onRefresh,
  onExport,
  hasData,
  refreshDisabled,
  stale,
  error,
}: {
  widget: WidgetModel;
  rangeIdx: number;
  setRangeIdx: (i: number) => void;
  onRefresh: () => void;
  onExport: () => void;
  hasData: boolean;
  refreshDisabled?: boolean;
  stale?: boolean;
  error?: boolean;
}) {
  return (
    <div className="flex items-center justify-between px-2.5 py-1.5 border-b border-slate-800 shrink-0">
      <div className="flex items-center gap-1.5">
        <span className="text-[11px] uppercase tracking-wider text-slate-400 truncate max-w-32">
          {widget.title ?? "Trend"}
        </span>
        {stale && (
          <span
            className="text-[9px] text-amber-500 flex items-center gap-0.5"
            title="Veri güncel değil"
          >
            <TrendingDown size={10} />
          </span>
        )}
        {error && (
          <span
            className="text-[9px] text-red-500 flex items-center gap-0.5"
            title="Bağlantı sorunu"
          >
            <WifiOff size={10} />
          </span>
        )}
      </div>

      <div className="flex items-center gap-1">
        {RANGES.map((r, i) => (
          <button
            key={r.label}
            onClick={() => {
              setRangeIdx(i);
            }}
            className={`text-[10px] px-1.5 py-0.5 rounded transition-colors ${
              rangeIdx === i
                ? "bg-cyan-600 text-white font-medium"
                : "text-slate-400 hover:text-slate-200 hover:bg-slate-800"
            }`}
          >
            {r.label}
          </button>
        ))}
        <button
          onClick={onRefresh}
          disabled={refreshDisabled}
          title="Yenile"
          className="text-slate-400 hover:text-slate-200 disabled:opacity-40 ml-0.5"
        >
          <TrendingUp size={12} />
        </button>
        <button
          onClick={onExport}
          disabled={!hasData}
          title="CSV dışa aktar"
          className="text-slate-400 hover:text-slate-200 disabled:opacity-40 ml-0.5"
        >
          <Download size={12} />
        </button>
      </div>
    </div>
  );
}

// ──────────────────────────────────────────── Helpers

/** "ns=3;s=FastUInt1" → "FastUInt1" */
function shortTag(tagId: string): string {
  const semi = tagId.lastIndexOf("=");
  return semi >= 0 && semi < tagId.length - 1 ? tagId.slice(semi + 1) : tagId;
}
