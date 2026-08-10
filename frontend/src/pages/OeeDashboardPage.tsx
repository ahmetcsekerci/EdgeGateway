import { useCallback, useEffect, useMemo, useState } from "react";
import {
  Bar,
  BarChart,
  CartesianGrid,
  Legend,
  PolarAngleAxis,
  RadialBar,
  RadialBarChart,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from "recharts";
import {
  AlertTriangle,
  Boxes,
  Clock3,
  Factory,
  Gauge,
  Loader2,
  RadioTower,
  RefreshCw,
  TimerOff,
} from "lucide-react";
import { getOeeDashboard } from "@/api/client";
import type { OeeDashboardResponse } from "@/api/types";

const WINDOW_OPTIONS = [
  { value: 8, label: "Current shift · 8h" },
  { value: 24, label: "Last 24 hours" },
  { value: 72, label: "Last 3 days" },
  { value: 168, label: "Last 7 days" },
];

function clampPercent(value: number): number {
  return Number.isFinite(value) ? Math.max(0, Math.min(100, value)) : 0;
}

function percent(value: number): string {
  return `${clampPercent(value).toFixed(1)}%`;
}

function shortDate(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? "—"
    : date.toLocaleString(undefined, {
        month: "short",
        day: "numeric",
        hour: "2-digit",
        minute: "2-digit",
      });
}

function gaugeColor(value: number): string {
  if (value >= 85) return "#34d399";
  if (value >= 70) return "#fbbf24";
  return "#f87171";
}

function RadialGauge({
  label,
  value,
  primary = false,
}: {
  label: string;
  value: number;
  primary?: boolean;
}) {
  const safeValue = clampPercent(value);
  const data = [{ value: safeValue, fill: gaugeColor(safeValue) }];

  return (
    <div
      className={`rounded-2xl border p-4 ${
        primary
          ? "border-emerald-500/30 bg-emerald-500/5"
          : "border-slate-800/70 bg-slate-900/60"
      }`}
    >
      <div className="relative mx-auto h-40 max-w-[190px]">
        <ResponsiveContainer width="100%" height="100%">
          <RadialBarChart
            cx="50%"
            cy="50%"
            innerRadius="74%"
            outerRadius="100%"
            barSize={12}
            data={data}
            startAngle={90}
            endAngle={-270}
          >
            <PolarAngleAxis
              type="number"
              domain={[0, 100]}
              angleAxisId={0}
              tick={false}
            />
            <RadialBar
              dataKey="value"
              background={{ fill: "#1e293b" }}
              cornerRadius={8}
              isAnimationActive
            />
          </RadialBarChart>
        </ResponsiveContainer>
        <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center">
          <span className={`${primary ? "text-4xl" : "text-3xl"} font-bold text-white tabular-nums`}>
            {safeValue.toFixed(1)}
          </span>
          <span className="text-xs text-slate-500">percent</span>
        </div>
      </div>
      <div className="text-center">
        <p className="text-sm font-semibold text-slate-200">{label}</p>
        <p className="mt-1 text-[11px] text-slate-500">
          {safeValue >= 85 ? "At or above target" : `${(85 - safeValue).toFixed(1)} pts below target`}
        </p>
      </div>
    </div>
  );
}

function MetricCard({
  label,
  value,
  detail,
  icon: Icon,
}: {
  label: string;
  value: string;
  detail: string;
  icon: typeof Boxes;
}) {
  return (
    <div className="rounded-xl border border-slate-800/70 bg-slate-900/60 p-4">
      <div className="flex items-start justify-between gap-3">
        <div>
          <p className="text-[11px] font-medium uppercase tracking-wider text-slate-500">{label}</p>
          <p className="mt-1 text-2xl font-semibold text-white tabular-nums">{value}</p>
          <p className="mt-1 text-xs text-slate-500">{detail}</p>
        </div>
        <Icon size={20} className="mt-1 text-emerald-400" />
      </div>
    </div>
  );
}

export default function OeeDashboardPage() {
  const [windowHours, setWindowHours] = useState(24);
  const [shiftHours, setShiftHours] = useState(8);
  const [data, setData] = useState<OeeDashboardResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(
    async (initial = false) => {
      if (initial) setLoading(true);
      else setRefreshing(true);
      try {
        setData(await getOeeDashboard(windowHours, shiftHours));
        setError(null);
      } catch (err) {
        setError(err instanceof Error ? err.message : "Unable to load OEE data");
      } finally {
        setLoading(false);
        setRefreshing(false);
      }
    },
    [shiftHours, windowHours],
  );

  useEffect(() => {
    void load(true);
    const interval = window.setInterval(() => void load(false), 15_000);
    return () => window.clearInterval(interval);
  }, [load]);

  const shiftChart = useMemo(
    () =>
      (data?.shifts ?? []).map((shift) => ({
        name: shift.shiftName,
        OEE: clampPercent(shift.oeePercent),
        Availability: clampPercent(shift.availabilityPercent),
        Performance: clampPercent(shift.performancePercent),
        Quality: clampPercent(shift.qualityPercent),
      })),
    [data],
  );

  if (loading && !data) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center gap-3 text-center">
        <Loader2 size={32} className="animate-spin text-emerald-400" />
        <p className="text-sm text-slate-400">Calculating production effectiveness…</p>
      </div>
    );
  }

  if (error && !data) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center text-center">
        <AlertTriangle size={42} className="mb-4 text-red-400" />
        <h2 className="text-lg font-semibold text-white">OEE dashboard unavailable</h2>
        <p className="mt-2 max-w-xl text-sm text-slate-500">{error}</p>
        <button
          onClick={() => void load(true)}
          className="mt-6 inline-flex items-center gap-2 rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500"
        >
          <RefreshCw size={15} /> Retry
        </button>
      </div>
    );
  }

  const current = data?.current;
  const hasProductionData = Boolean(
    current &&
      (current.totalPartsProduced > 0 ||
        current.actualRunMinutes > 0 ||
        data!.downtimePareto.length > 0 ||
        data!.shifts.length > 0),
  );

  return (
    <div className="space-y-6">
      <div className="flex flex-col gap-4 xl:flex-row xl:items-end xl:justify-between">
        <div>
          <div className="flex items-center gap-2">
            <Gauge size={22} className="text-emerald-400" />
            <h1 className="text-2xl font-bold tracking-tight text-white">OEE Analytics</h1>
          </div>
          <p className="mt-1 text-sm text-slate-500">
            Availability × Performance × Quality, refreshed every 15 seconds
          </p>
        </div>
        <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
          <label className="text-xs text-slate-500">
            Analysis window
            <select
              value={windowHours}
              onChange={(event) => setWindowHours(Number(event.target.value))}
              className="mt-1 block w-full rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-200 focus:border-emerald-500 focus:outline-none"
            >
              {WINDOW_OPTIONS.map((option) => (
                <option key={option.value} value={option.value}>{option.label}</option>
              ))}
            </select>
          </label>
          {data?.usesConfiguredShiftSchedule ? (
            <div className="text-xs text-slate-500">
              Shift schedule
              <div className="mt-1 rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-200">
                Configured · {data.siteTimeZone}
              </div>
            </div>
          ) : (
            <label className="text-xs text-slate-500">
              Shift length
              <select
                value={shiftHours}
                onChange={(event) => setShiftHours(Number(event.target.value))}
                className="mt-1 block w-full rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-200 focus:border-emerald-500 focus:outline-none"
              >
                <option value={8}>8 hours</option>
                <option value={12}>12 hours</option>
              </select>
            </label>
          )}
          <button
            onClick={() => void load(false)}
            disabled={refreshing}
            className="mt-auto inline-flex h-[38px] items-center justify-center gap-2 rounded-lg border border-slate-700 bg-slate-900 px-3 text-sm text-slate-300 hover:bg-slate-800 disabled:opacity-50"
          >
            <RefreshCw size={14} className={refreshing ? "animate-spin" : ""} />
            Refresh
          </button>
        </div>
      </div>

      {error && data && (
        <div className="flex items-center gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-xs text-amber-300">
          <AlertTriangle size={15} /> Latest refresh failed; showing the most recent data. {error}
        </div>
      )}

      {current && current.dataWarnings.length > 0 && (
        <div className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-xs text-amber-200">
          <div className="flex items-start gap-2">
            <AlertTriangle size={15} className="mt-0.5 shrink-0" />
            <div className="space-y-1">
              {current.dataWarnings.map((warning) => (
                <p key={warning}>{warning}</p>
              ))}
            </div>
          </div>
        </div>
      )}

      {!hasProductionData || !current ? (
        <div className="flex min-h-[360px] flex-col items-center justify-center rounded-2xl border border-dashed border-slate-700 bg-slate-900/40 text-center">
          <Factory size={44} className="mb-4 text-slate-600" />
          <h2 className="text-lg font-semibold text-slate-300">No production data in this window</h2>
          <p className="mt-2 max-w-md text-sm text-slate-500">
            Production, cycle-time, quality, and downtime tags have not produced enough data to calculate OEE.
          </p>
        </div>
      ) : (
        <>
          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-5">
            <RadialGauge label="Overall OEE" value={current.oeePercent} primary />
            <RadialGauge label="Availability" value={current.availabilityPercent} />
            <RadialGauge label="Performance" value={current.performancePercent} />
            <RadialGauge label="Quality" value={current.qualityPercent} />
          </section>

          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
            <MetricCard
              label="Total output"
              value={current.totalPartsProduced.toLocaleString()}
              detail={`${current.defectiveParts.toLocaleString()} defective parts`}
              icon={Boxes}
            />
            <MetricCard
              label="Runtime"
              value={`${current.actualRunMinutes.toFixed(0)} min`}
              detail={`${current.plannedProductionMinutes.toFixed(0)} planned minutes`}
              icon={Clock3}
            />
            <MetricCard
              label="Downtime"
              value={`${current.downtimeMinutes.toFixed(0)} min`}
              detail={`${percent((current.downtimeMinutes / Math.max(current.plannedProductionMinutes, 1)) * 100)} of planned time`}
              icon={TimerOff}
            />
            <MetricCard
              label="Ideal cycle"
              value={`${current.idealCycleTimeSeconds.toFixed(2)} s`}
              detail={`${shortDate(current.windowStartUtc)} → ${shortDate(current.windowEndUtc)}`}
              icon={Factory}
            />
            <MetricCard
              label="Data coverage"
              value={percent(current.dataCoveragePercent)}
              detail={`${current.unknownStateMinutes.toFixed(0)} min unknown · ${current.evaluatedProductionMinutes.toFixed(0)} min evaluated`}
              icon={RadioTower}
            />
          </section>

          <section className="grid grid-cols-1 gap-6 2xl:grid-cols-2">
            <div className="rounded-2xl border border-slate-800/70 bg-slate-900/60 p-5">
              <div className="mb-5">
                <h2 className="font-semibold text-white">Downtime Pareto</h2>
                <p className="mt-1 text-xs text-slate-500">Largest losses first for the selected window</p>
              </div>
              {data!.downtimePareto.length === 0 ? (
                <div className="flex h-72 items-center justify-center text-sm text-slate-500">No downtime recorded</div>
              ) : (
                <div className="h-72">
                  <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={data!.downtimePareto} layout="vertical" margin={{ left: 20, right: 24 }}>
                      <CartesianGrid stroke="#1e293b" strokeDasharray="3 3" horizontal={false} />
                      <XAxis type="number" tick={{ fill: "#64748b", fontSize: 11 }} unit="m" />
                      <YAxis dataKey="reason" type="category" width={110} tick={{ fill: "#94a3b8", fontSize: 11 }} />
                      <Tooltip
                        cursor={{ fill: "rgba(51,65,85,0.25)" }}
                        contentStyle={{ background: "#0f172a", border: "1px solid #334155", borderRadius: 8 }}
                        formatter={(value) => [`${Number(value).toFixed(1)} min`, "Downtime"]}
                      />
                      <Bar dataKey="minutes" fill="#f59e0b" radius={[0, 5, 5, 0]} />
                    </BarChart>
                  </ResponsiveContainer>
                </div>
              )}
            </div>

            <div className="rounded-2xl border border-slate-800/70 bg-slate-900/60 p-5">
              <div className="mb-5">
                <h2 className="font-semibold text-white">Shift Comparison</h2>
                <p className="mt-1 text-xs text-slate-500">
                  {data!.usesConfiguredShiftSchedule
                    ? `OEE factor consistency across configured shifts · ${data!.siteTimeZone}`
                    : `OEE factor consistency across ${shiftHours}-hour shifts`}
                </p>
              </div>
              {shiftChart.length === 0 ? (
                <div className="flex h-72 items-center justify-center text-sm text-slate-500">No completed shifts available</div>
              ) : (
                <div className="h-72">
                  <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={shiftChart} margin={{ left: 0, right: 8 }}>
                      <CartesianGrid stroke="#1e293b" strokeDasharray="3 3" vertical={false} />
                      <XAxis dataKey="name" tick={{ fill: "#94a3b8", fontSize: 11 }} />
                      <YAxis domain={[0, 100]} tick={{ fill: "#64748b", fontSize: 11 }} unit="%" />
                      <Tooltip
                        cursor={{ fill: "rgba(51,65,85,0.25)" }}
                        contentStyle={{ background: "#0f172a", border: "1px solid #334155", borderRadius: 8 }}
                        formatter={(value) => `${Number(value).toFixed(1)}%`}
                      />
                      <Legend wrapperStyle={{ fontSize: 11 }} />
                      <Bar dataKey="OEE" fill="#34d399" radius={[3, 3, 0, 0]} />
                      <Bar dataKey="Availability" fill="#60a5fa" radius={[3, 3, 0, 0]} />
                      <Bar dataKey="Performance" fill="#a78bfa" radius={[3, 3, 0, 0]} />
                      <Bar dataKey="Quality" fill="#fbbf24" radius={[3, 3, 0, 0]} />
                    </BarChart>
                  </ResponsiveContainer>
                </div>
              )}
            </div>
          </section>
        </>
      )}

      <p className="text-right text-[11px] text-slate-600">
        {current ? `Calculated ${shortDate(current.calculatedAtUtc)}` : "Awaiting calculation"}
        {refreshing ? " · refreshing…" : " · live polling active"}
      </p>
    </div>
  );
}
