// =====================================================
// EdgeGateway — Yönetici pano widget'ları
// =====================================================

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTagValue } from "@/telemetry/useTelemetry";
import { telemetryStore } from "@/telemetry/TelemetryStore";
import { getAlarmSummary, getTrend, type TrendResponse } from "@/api/scada";
import {
  formatValue,
  normalize,
  resolveColor,
  type WidgetModel,
} from "./types";
import type { WidgetProps } from "./ProcessWidgets";
import { GaugeWidget } from "./ProcessWidgets";
import { Download, TrendingUp, TrendingDown, Minus } from "lucide-react";

const SERIES_COLORS = [
  "#22d3ee", "#f97316", "#22c55e", "#e11d48",
  "#a855f7", "#facc15", "#3b82f6", "#ec4899",
];

function Panel({
  title,
  right,
  children,
}: {
  title?: string;
  right?: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <div className="w-full h-full flex flex-col bg-slate-900/60 border border-slate-800 rounded-lg overflow-hidden">
      {(title || right) && (
        <div className="flex items-center justify-between px-2.5 py-1.5 border-b border-slate-800 shrink-0">
          <span className="text-[11px] uppercase tracking-wider text-slate-400 truncate">
            {title}
          </span>
          {right}
        </div>
      )}
      <div className="flex-1 min-h-0">{children}</div>
    </div>
  );
}

// --------------------------------------------------------------- KPI card

export function KpiCardWidget({ widget }: WidgetProps) {
  const tv = useTagValue(widget.binding?.tagId);
  const b = widget.binding ?? {};
  const value = tv?.value;
  const color = resolveColor(value ?? 0, b.thresholds, widget.color ?? "#22d3ee");

  // Basit yön göstergesi: son değeri öncekiyle karşılaştır.
  const prevRef = useRef<number | undefined>(undefined);
  const [trend, setTrend] = useState<"up" | "down" | "flat">("flat");

  useEffect(() => {
    if (value == null) return;
    const prev = prevRef.current;
    if (prev != null && Math.abs(value - prev) > 1e-9) {
      setTrend(value > prev ? "up" : "down");
    }
    prevRef.current = value;
  }, [value]);

  const TrendIcon = trend === "up" ? TrendingUp : trend === "down" ? TrendingDown : Minus;
  const trendColor =
    trend === "up" ? "text-emerald-400" : trend === "down" ? "text-red-400" : "text-slate-500";

  return (
    <Panel title={widget.title}>
      <div className="h-full flex flex-col justify-center px-3">
        <div className="flex items-end gap-1.5">
          <span className="text-3xl font-bold tabular-nums leading-none" style={{ color }}>
            {formatValue(value, b.decimals ?? 1)}
          </span>
          {b.unit && <span className="text-xs text-slate-400 mb-0.5">{b.unit}</span>}
          <TrendIcon size={16} className={`ml-auto mb-1 ${trendColor}`} />
        </div>
        <div className="text-[10px] text-slate-500 mt-1 truncate font-mono">
          {b.tagId ?? "etiket bağlı değil"}
        </div>
      </div>
    </Panel>
  );
}

// -------------------------------------------------------------- Bar chart

/** Birden çok etiketin anlık değerlerini yatay çubuklarla karşılaştırır. */
export function BarChartWidget({ widget }: WidgetProps) {
  const tagIds = widget.binding?.tagIds ?? [];
  const [, forceRender] = useState(0);

  // Bu widget birden çok etiket izler; hepsine abone olup tek seferde tazeler.
  useEffect(() => {
    if (tagIds.length === 0) return;
    const unsubs = tagIds.map((id) =>
      telemetryStore.subscribeTag(id, () => forceRender((n) => n + 1)),
    );
    return () => unsubs.forEach((u) => u());
  }, [tagIds.join("|")]); // eslint-disable-line react-hooks/exhaustive-deps

  const b = widget.binding ?? {};
  const rows = tagIds.map((id) => ({
    id,
    value: telemetryStore.getValue(id)?.value ?? 0,
  }));
  const max = Math.max(b.max ?? 0, ...rows.map((r) => r.value), 1);

  return (
    <Panel title={widget.title}>
      {rows.length === 0 ? (
        <Empty>Çubuk grafiği için etiket seçin</Empty>
      ) : (
        <div className="h-full overflow-y-auto px-2.5 py-2 space-y-1.5">
          {rows.map((r, i) => {
            const pct = normalize(r.value, b.min ?? 0, max) * 100;
            const color = SERIES_COLORS[i % SERIES_COLORS.length];
            return (
              <div key={r.id}>
                <div className="flex justify-between text-[10px] mb-0.5">
                  <span className="text-slate-400 truncate max-w-[65%] font-mono" title={r.id}>
                    {shortTag(r.id)}
                  </span>
                  <span className="text-slate-200 tabular-nums">
                    {formatValue(r.value, b.decimals ?? 1)}
                  </span>
                </div>
                <div className="h-2 bg-slate-800 rounded overflow-hidden">
                  <div
                    className="h-full rounded"
                    style={{ width: `${pct}%`, background: color, transition: "width 400ms ease-out" }}
                  />
                </div>
              </div>
            );
          })}
        </div>
      )}
    </Panel>
  );
}

// ------------------------------------------------------------- Alarm badge

export function AlarmBadgeWidget({ widget }: WidgetProps) {
  const [summary, setSummary] = useState({ critical: 0, warning: 0, unack: 0 });

  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      try {
        const s = await getAlarmSummary();
        if (!cancelled) {
          setSummary({
            critical: s.criticalActive,
            warning: s.warningActive,
            unack: s.unacknowledged,
          });
        }
      } catch {
        /* pano kritik değil */
      }
    };
    load();
    const iv = setInterval(load, 5000);
    return () => {
      cancelled = true;
      clearInterval(iv);
    };
  }, []);

  const total = summary.critical + summary.warning;

  return (
    <Panel title={widget.title}>
      <div className="h-full flex items-center justify-around px-2">
        <div className="text-center">
          <div
            className={`text-3xl font-bold leading-none ${
              total > 0 ? "text-red-400" : "text-emerald-400"
            }`}
          >
            {total}
          </div>
          <div className="text-[10px] text-slate-500 mt-1">ACTIVE</div>
        </div>
        <div className="text-center">
          <div className="text-xl font-semibold text-amber-400 leading-none">
            {summary.unack}
          </div>
          <div className="text-[10px] text-slate-500 mt-1">UNACK</div>
        </div>
      </div>
    </Panel>
  );
}

// ------------------------------------------------------------ StatusMatrix

/** Etiket başına renkli durum hücresi ızgarası. */
export function StatusMatrixWidget({ widget }: WidgetProps) {
  const tagIds = widget.binding?.tagIds ?? [];
  const [, forceRender] = useState(0);

  useEffect(() => {
    if (tagIds.length === 0) return;
    const unsubs = tagIds.map((id) =>
      telemetryStore.subscribeTag(id, () => forceRender((n) => n + 1)),
    );
    return () => unsubs.forEach((u) => u());
  }, [tagIds.join("|")]); // eslint-disable-line react-hooks/exhaustive-deps

  const b = widget.binding ?? {};

  return (
    <Panel title={widget.title}>
      {tagIds.length === 0 ? (
        <Empty>Durum matrisi için etiket seçin</Empty>
      ) : (
        <div className="h-full overflow-y-auto p-2 grid grid-cols-2 sm:grid-cols-3 gap-1.5 content-start">
          {tagIds.map((id) => {
            const tv = telemetryStore.getValue(id);
            const value = tv?.value ?? 0;
            const bad = tv == null || tv.quality !== 0;
            const color = bad
              ? "#475569"
              : resolveColor(value, b.thresholds, widget.color ?? "#22c55e");

            return (
              <div
                key={id}
                className="rounded px-1.5 py-1 border border-slate-700/60"
                style={{ background: `${color}22` }}
                title={id}
              >
                <div className="text-[9px] text-slate-400 truncate font-mono">
                  {shortTag(id)}
                </div>
                <div className="text-sm font-bold tabular-nums" style={{ color }}>
                  {bad ? "—" : formatValue(value, b.decimals ?? 1)}
                </div>
              </div>
            );
          })}
        </div>
      )}
    </Panel>
  );
}

// ------------------------------------------------------------------ Trend

const RANGES = [
  { label: "15m", ms: 15 * 60_000 },
  { label: "1h", ms: 60 * 60_000 },
  { label: "6h", ms: 6 * 60 * 60_000 },
  { label: "24h", ms: 24 * 60 * 60_000 },
  { label: "7d", ms: 7 * 24 * 60 * 60_000 },
];

/**
 * Çok etiketli geçmiş trend grafiği.
 * Veriyi /api/history/trend üzerinden LTTB ile altörneklenmiş olarak alır.
 */
export function TrendWidget({ widget }: WidgetProps) {
  const tagIds = useMemo(
    () => widget.binding?.tagIds ?? [],
    [widget.binding?.tagIds],
  );

  const [rangeMs, setRangeMs] = useState(RANGES[1].ms);
  const [data, setData] = useState<TrendResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [hover, setHover] = useState<{ x: number; y: number; idx: number } | null>(null);
  const canvasRef = useRef<HTMLCanvasElement>(null);

  const load = useCallback(async () => {
    if (tagIds.length === 0) {
      setData(null);
      return;
    }
    setLoading(true);
    setError(null);
    try {
      const to = new Date();
      const from = new Date(to.getTime() - rangeMs);
      setData(await getTrend(tagIds, from.toISOString(), to.toISOString(), 1000));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Trend verisi alınamadı");
    } finally {
      setLoading(false);
    }
  }, [tagIds.join("|"), rangeMs]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    load();
    const iv = setInterval(load, 15_000);
    return () => clearInterval(iv);
  }, [load]);

  // ---- çizim ----
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    const rect = canvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    if (canvas.width !== rect.width * dpr || canvas.height !== rect.height * dpr) {
      canvas.width = rect.width * dpr;
      canvas.height = rect.height * dpr;
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    }

    const w = rect.width;
    const h = rect.height;
    ctx.clearRect(0, 0, w, h);

    const series = data?.series?.filter((s) => s.points.length > 0) ?? [];
    if (series.length === 0) return;

    const margin = { top: 8, right: 8, bottom: 18, left: 44 };
    const pw = w - margin.left - margin.right;
    const ph = h - margin.top - margin.bottom;
    if (pw <= 0 || ph <= 0) return;

    // Ortak Y ölçeği (tüm seriler)
    let yMin = Infinity;
    let yMax = -Infinity;
    for (const s of series) {
      yMin = Math.min(yMin, s.min);
      yMax = Math.max(yMax, s.max);
    }
    if (yMin === yMax) {
      yMin -= 1;
      yMax += 1;
    }
    const yPad = (yMax - yMin) * 0.08;
    yMin -= yPad;
    yMax += yPad;

    const t0 = new Date(data!.from).getTime();
    const t1 = new Date(data!.to).getTime();
    const sx = (t: number) => margin.left + ((t - t0) / Math.max(1, t1 - t0)) * pw;
    const sy = (v: number) => margin.top + ph - ((v - yMin) / (yMax - yMin)) * ph;

    // ızgara + Y ekseni
    ctx.strokeStyle = "#1e293b";
    ctx.lineWidth = 1;
    ctx.fillStyle = "#64748b";
    ctx.font = "9px ui-monospace, monospace";
    ctx.textAlign = "right";
    for (let i = 0; i <= 4; i++) {
      const y = margin.top + (ph / 4) * i;
      ctx.beginPath();
      ctx.moveTo(margin.left, y);
      ctx.lineTo(w - margin.right, y);
      ctx.stroke();
      ctx.fillText((yMax - ((yMax - yMin) / 4) * i).toFixed(1), margin.left - 5, y + 3);
    }

    // X ekseni etiketleri
    ctx.textAlign = "center";
    for (let i = 0; i <= 3; i++) {
      const t = t0 + ((t1 - t0) / 3) * i;
      const d = new Date(t);
      ctx.fillText(
        `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`,
        margin.left + (pw / 3) * i,
        h - 5,
      );
    }

    // seriler
    series.forEach((s, i) => {
      ctx.strokeStyle = SERIES_COLORS[i % SERIES_COLORS.length];
      ctx.lineWidth = 1.6;
      ctx.beginPath();
      s.points.forEach((p, idx) => {
        const x = sx(new Date(p.timestamp).getTime());
        const y = sy(p.value);
        if (idx === 0) ctx.moveTo(x, y);
        else ctx.lineTo(x, y);
      });
      ctx.stroke();
    });

    // imleç
    if (hover) {
      ctx.strokeStyle = "#94a3b8";
      ctx.setLineDash([3, 3]);
      ctx.beginPath();
      ctx.moveTo(hover.x, margin.top);
      ctx.lineTo(hover.x, margin.top + ph);
      ctx.stroke();
      ctx.setLineDash([]);
    }
  }, [data, hover]);

  const exportCsv = () => {
    if (!data) return;
    const lines = ["tagId,timestamp,value"];
    for (const s of data.series) {
      for (const p of s.points) {
        lines.push(`"${s.tagId}",${p.timestamp},${p.value}`);
      }
    }
    const blob = new Blob([lines.join("\n")], { type: "text/csv;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `trend_${new Date().toISOString().slice(0, 19).replace(/[:T]/g, "")}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  };

  return (
    <Panel
      title={widget.title}
      right={
        <div className="flex items-center gap-1">
          {RANGES.map((r) => (
            <button
              key={r.label}
              onClick={() => setRangeMs(r.ms)}
              className={`text-[10px] px-1.5 py-0.5 rounded ${
                rangeMs === r.ms
                  ? "bg-cyan-600 text-white"
                  : "text-slate-400 hover:text-slate-200"
              }`}
            >
              {r.label}
            </button>
          ))}
          <button
            onClick={exportCsv}
            disabled={!data}
            title="CSV dışa aktar"
            className="text-slate-400 hover:text-slate-200 disabled:opacity-40 ml-0.5"
          >
            <Download size={12} />
          </button>
        </div>
      }
    >
      {tagIds.length === 0 ? (
        <Empty>Trend için etiket seçin</Empty>
      ) : (
        <div className="relative h-full">
          <canvas
            ref={canvasRef}
            className="w-full h-full block"
            onMouseMove={(e) => {
              const r = e.currentTarget.getBoundingClientRect();
              setHover({ x: e.clientX - r.left, y: e.clientY - r.top, idx: 0 });
            }}
            onMouseLeave={() => setHover(null)}
          />

          {/* seri açıklaması */}
          <div className="absolute top-1 left-11 flex flex-wrap gap-x-2 gap-y-0.5 pointer-events-none">
            {(data?.series ?? []).map((s, i) => (
              <span key={s.tagId} className="text-[9px] flex items-center gap-1">
                <span
                  className="inline-block w-2 h-0.5"
                  style={{ background: SERIES_COLORS[i % SERIES_COLORS.length] }}
                />
                <span className="text-slate-400 font-mono">{shortTag(s.tagId)}</span>
                <span className="text-slate-300 tabular-nums">{s.last.toFixed(1)}</span>
              </span>
            ))}
          </div>

          {loading && !data && (
            <div className="absolute inset-0 flex items-center justify-center text-[11px] text-slate-500">
              Yükleniyor…
            </div>
          )}
          {error && (
            <div className="absolute inset-x-0 bottom-0 text-[10px] text-red-300 px-2 py-1 bg-red-950/60 truncate">
              {error}
            </div>
          )}
          {!loading && !error && data && data.series.every((s) => s.points.length === 0) && (
            <div className="absolute inset-0 flex items-center justify-center text-[11px] text-slate-500">
              Bu aralıkta geçmiş veri yok
            </div>
          )}
        </div>
      )}
    </Panel>
  );
}

// ------------------------------------------------------------------ Dial

/** Gösterge yüzü — süreç göstergesini pano çerçevesi içinde yeniden kullanır. */
export function DialWidget({ widget }: WidgetProps) {
  return (
    <Panel title={widget.title}>
      <div className="h-full p-1">
        <GaugeWidget widget={{ ...widget, title: undefined } as WidgetModel} />
      </div>
    </Panel>
  );
}

// --------------------------------------------------------------- yardımcı

function Empty({ children }: { children: React.ReactNode }) {
  return (
    <div className="h-full flex items-center justify-center text-[11px] text-slate-500 px-3 text-center">
      {children}
    </div>
  );
}

/** "ns=3;s=FastUInt1" → "FastUInt1" (uzun NodeId'leri kısalt). */
function shortTag(tagId: string): string {
  const semi = tagId.lastIndexOf("=");
  return semi >= 0 && semi < tagId.length - 1 ? tagId.slice(semi + 1) : tagId;
}
