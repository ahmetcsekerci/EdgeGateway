// =====================================================
// EdgeGateway — Executive Dashboard (Overview)
// Zero-clutter, KPI-focused CEO view
// =====================================================

import { useEffect, useState, useCallback } from "react";
import {
  BarChart3,
  TrendingUp,
  TrendingDown,
  AlertTriangle,
  Bell,
  Gauge,
  Factory,
  Zap,
  Clock,
  Loader2,
} from "lucide-react";
import {
  getGatewayStatus,
  getPrivateActiveAlarms,
  getPrivateOeeSnapshot,
  getPrivateEnergySnapshot,
  getPrivateAlarmSummary,
} from "@/api/client";
import type {
  GatewayStatus,
  AlarmSummary,
  OeeSnapshot,
  EnergySnapshot,
} from "@/api/types";
import type { ScadaAlarmEvent } from "@/api/scada";

/** OEE hedefi (%). Uretimde tesis bazli yapilandirmadan gelmelidir. */
const OEE_TARGET_PERCENT = 85;
import { useEdgeSignalR } from "@/hooks/useEdgeSignalR";

// KPI Card component
function KpiCard({
  title,
  value,
  unit,
  icon: Icon,
  trend,
  color = "emerald",
  subtitle,
}: {
  title: string;
  value: string | number;
  unit?: string;
  icon: React.ComponentType<{ size?: number; className?: string }>;
  trend?: { value: number; isUp: boolean };
  color?: "emerald" | "blue" | "amber" | "red" | "purple" | "teal";
  subtitle?: string;
}) {
  const colorMap = {
    emerald: "from-emerald-500/20 to-emerald-600/5 border-emerald-500/30",
    blue: "from-blue-500/20 to-blue-600/5 border-blue-500/30",
    amber: "from-amber-500/20 to-amber-600/5 border-amber-500/30",
    red: "from-red-500/20 to-red-600/5 border-red-500/30",
    purple: "from-purple-500/20 to-purple-600/5 border-purple-500/30",
    teal: "from-teal-500/20 to-teal-600/5 border-teal-500/30",
  };

  const iconColorMap = {
    emerald: "text-emerald-400",
    blue: "text-blue-400",
    amber: "text-amber-400",
    red: "text-red-400",
    purple: "text-purple-400",
    teal: "text-teal-400",
  };

  return (
    <div
      className={`relative overflow-hidden rounded-2xl border bg-gradient-to-br ${colorMap[color]} p-6 backdrop-blur-sm`}
    >
      <div className="flex items-start justify-between">
        <div className="space-y-1">
          <p className="text-sm font-medium text-slate-400">{title}</p>
          <div className="flex items-baseline gap-1.5">
            <span className="text-3xl font-bold tracking-tight text-white">
              {value}
            </span>
            {unit && <span className="text-sm text-slate-400">{unit}</span>}
          </div>
          {subtitle && <p className="text-xs text-slate-500">{subtitle}</p>}
        </div>
        <div
          className={`flex h-12 w-12 items-center justify-center rounded-xl bg-slate-800/50 ${iconColorMap[color]}`}
        >
          <Icon size={24} />
        </div>
      </div>

      {trend && (
        <div className="mt-3 flex items-center gap-1.5">
          {trend.isUp ? (
            <TrendingUp size={14} className="text-emerald-400" />
          ) : (
            <TrendingDown size={14} className="text-red-400" />
          )}
          <span
            className={`text-xs font-medium ${
              trend.isUp ? "text-emerald-400" : "text-red-400"
            }`}
          >
            {trend.value}%
          </span>
          <span className="text-xs text-slate-500">vs last period</span>
        </div>
      )}

      {/* Decorative gradient glow */}
      <div
        className={`absolute -bottom-6 -right-6 h-24 w-24 rounded-full opacity-20 blur-2xl ${
          color === "emerald"
            ? "bg-emerald-500"
            : color === "red"
              ? "bg-red-500"
              : color === "amber"
                ? "bg-amber-500"
                : "bg-blue-500"
        }`}
      />
    </div>
  );
}

// OEE Ring component
function OeeRing({ value, target }: { value: number; target: number }) {
  const radius = 60;
  const circumference = 2 * Math.PI * radius;
  const progress = Math.min(value / 100, 1);
  const dashOffset = circumference * (1 - progress);

  const getOeeColor = (v: number) => {
    if (v >= 85) return "stroke-emerald-400";
    if (v >= 70) return "stroke-amber-400";
    return "stroke-red-400";
  };

  return (
    <div className="flex flex-col items-center">
      <div className="relative">
        <svg width="160" height="160" className="-rotate-90">
          {/* Background track */}
          <circle
            cx="80"
            cy="80"
            r={radius}
            fill="none"
            stroke="rgb(30 41 59)"
            strokeWidth="10"
          />
          {/* Progress arc */}
          <circle
            cx="80"
            cy="80"
            r={radius}
            fill="none"
            className={getOeeColor(value)}
            strokeWidth="10"
            strokeLinecap="round"
            strokeDasharray={circumference}
            strokeDashoffset={dashOffset}
            style={{ transition: "stroke-dashoffset 1s ease-out" }}
          />
        </svg>
        <div className="absolute inset-0 flex flex-col items-center justify-center">
          <span className="text-3xl font-bold text-white">
            {value.toFixed(1)}
          </span>
          <span className="text-sm text-slate-400">%</span>
        </div>
      </div>
      <p className="mt-2 text-xs text-slate-500">Target: {target}%</p>
    </div>
  );
}

export default function ExecutiveDashboard() {
  const [status, setStatus] = useState<GatewayStatus | null>(null);
  const [alarms, setAlarms] = useState<AlarmSummary | null>(null);
  const [recentAlarms, setRecentAlarms] = useState<ScadaAlarmEvent[]>([]);
  const [oee, setOee] = useState<OeeSnapshot | null>(null);
  const [energy, setEnergy] = useState<EnergySnapshot | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const { connected, lastReceived } = useEdgeSignalR();

  // Backend AlarmSummary toplam alan tasimaz — severity bazinda toplanir.
  const totalActiveAlarms = alarms
    ? alarms.criticalActive + alarms.warningActive + alarms.infoActive
    : 0;

  const fetchData = useCallback(async () => {
    try {
      setLoading(true);
      const [statusRes, alarmRes, activeRes, oeeRes, energyRes] =
        await Promise.all([
          getGatewayStatus(),
          getPrivateAlarmSummary(),
          getPrivateActiveAlarms(),
          getPrivateOeeSnapshot(),
          getPrivateEnergySnapshot(),
        ]);
      setStatus(statusRes);
      setAlarms(alarmRes);
      setRecentAlarms(activeRes);
      setOee(oeeRes);
      setEnergy(energyRes);
      setError(null);
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Failed to load dashboard data",
      );
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    fetchData();
    // Refresh every 15 seconds
    const interval = setInterval(fetchData, 15_000);
    return () => clearInterval(interval);
  }, [fetchData]);

  // When a new TagValue arrives via SignalR, refresh alarm summary
  useEffect(() => {
    if (lastReceived) {
      getPrivateAlarmSummary().then(setAlarms).catch(console.error);
    }
  }, [lastReceived]);

  if (loading && !status) {
    return (
      <div className="flex items-center justify-center py-24">
        <Loader2 size={32} className="animate-spin text-emerald-400" />
      </div>
    );
  }

  if (error && !status) {
    return (
      <div className="flex flex-col items-center justify-center py-24 text-center">
        <AlertTriangle size={40} className="text-red-400 mb-4" />
        <p className="text-slate-300 text-lg">Unable to load dashboard</p>
        <p className="text-slate-500 text-sm mt-1">{error}</p>
        <button
          onClick={fetchData}
          className="mt-6 rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500 transition-colors"
        >
          Retry
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Page header */}
      <div className="flex items-center justify-between">
        <div>
          <h1 className="text-2xl font-bold tracking-tight text-white">
            Plant Overview
          </h1>
          <p className="mt-1 text-sm text-slate-400">
            Real-time operational intelligence
          </p>
        </div>
        <div className="flex items-center gap-2 rounded-full bg-slate-800/60 px-3 py-1.5 text-xs text-slate-400">
          <Clock size={14} />
          <span>Auto-refresh 15s</span>
          {!connected && (
            <span className="ml-1 rounded-full bg-amber-500/20 px-1.5 py-0.5 text-[10px] text-amber-400">
              polling
            </span>
          )}
        </div>
      </div>

      {/* Top row: Alarm summary cards */}
      {alarms && (
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
          <KpiCard
            title="Active Alarms"
            value={totalActiveAlarms}
            icon={AlertTriangle}
            color={totalActiveAlarms > 0 ? "red" : "emerald"}
            subtitle={totalActiveAlarms > 0 ? "Requires attention" : "All clear"}
          />
          <KpiCard
            title="Critical"
            value={alarms.criticalActive}
            icon={AlertTriangle}
            color={alarms.criticalActive > 0 ? "red" : "emerald"}
            subtitle={
              alarms.criticalActive > 0
                ? "Urgent action needed"
                : "No critical alarms"
            }
          />
          <KpiCard
            title="Warnings"
            value={alarms.warningActive}
            icon={AlertTriangle}
            color="amber"
          />
          <KpiCard
            title="Unacknowledged"
            value={alarms.unacknowledged}
            icon={AlertTriangle}
            color="blue"
            subtitle={`${alarms.totalToday} alarms today`}
          />
        </div>
      )}

      {/* Middle row: OEE + Energy */}
      <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
        {/* OEE Card */}
        <div className="rounded-2xl border border-slate-800/60 bg-slate-900/60 p-6 backdrop-blur-sm">
          <div className="flex items-center gap-3 mb-4">
            <Factory size={20} className="text-emerald-400" />
            <h2 className="text-lg font-semibold text-white">
              Overall Equipment Effectiveness
            </h2>
          </div>
          {oee ? (
            <div className="flex flex-col items-center sm:flex-row sm:items-start sm:justify-around">
              <OeeRing value={oee.oeePercent} target={OEE_TARGET_PERCENT} />
              <div className="mt-4 sm:mt-0 grid grid-cols-3 gap-4 text-center">
                <div>
                  <p className="text-2xl font-bold text-white">
                    {oee.availabilityPercent.toFixed(1)}%
                  </p>
                  <p className="text-xs text-slate-400 mt-1">Availability</p>
                </div>
                <div>
                  <p className="text-2xl font-bold text-white">
                    {oee.performancePercent.toFixed(1)}%
                  </p>
                  <p className="text-xs text-slate-400 mt-1">Performance</p>
                </div>
                <div>
                  <p className="text-2xl font-bold text-white">
                    {oee.qualityPercent.toFixed(1)}%
                  </p>
                  <p className="text-xs text-slate-400 mt-1">Quality</p>
                </div>
              </div>
            </div>
          ) : (
            <p className="text-slate-500 text-sm py-8 text-center">
              No OEE data available — configure OEE tags to enable tracking
            </p>
          )}
        </div>

        {/* Energy Card */}
        <div className="rounded-2xl border border-slate-800/60 bg-slate-900/60 p-6 backdrop-blur-sm">
          <div className="flex items-center gap-3 mb-4">
            <Zap size={20} className="text-amber-400" />
            <h2 className="text-lg font-semibold text-white">
              Energy Consumption
            </h2>
          </div>
          {energy ? (
            <div className="space-y-4">
              <div className="flex items-baseline gap-2">
                <span className="text-4xl font-bold text-white">
                  {energy.totalEnergyKwh.toLocaleString()}
                </span>
                <span className="text-sm text-slate-400">kWh</span>
              </div>
              <div className="grid grid-cols-2 gap-4">
                <div>
                  <p className="text-xs text-slate-400">Peak Demand</p>
                  <p className="text-lg font-semibold text-white">
                    {energy.peakPowerKw.toFixed(1)} kW
                  </p>
                </div>
                <div>
                  <p className="text-xs text-slate-400">Instant Power</p>
                  <p className="text-lg font-semibold text-white">
                    {energy.instantPowerKw.toFixed(1)} kW
                  </p>
                </div>
                <div>
                  <p className="text-xs text-slate-400">Est. Daily Cost</p>
                  <p className="text-lg font-semibold text-white">
                    €{energy.estimatedDailyCost.toFixed(2)}
                  </p>
                </div>
                <div>
                  <p className="text-xs text-slate-400">Est. Monthly Cost</p>
                  <p className="text-lg font-semibold text-white">
                    €{energy.estimatedMonthlyCost.toFixed(2)}
                  </p>
                </div>
              </div>
            </div>
          ) : (
            <p className="text-slate-500 text-sm py-8 text-center">
              No energy data available — configure energy tags to enable
              tracking
            </p>
          )}
        </div>
      </div>

      {/* Bottom row: Recent Alarms */}
      {recentAlarms.length > 0 && (
        <div className="rounded-2xl border border-slate-800/60 bg-slate-900/60 p-6 backdrop-blur-sm">
          <div className="flex items-center gap-3 mb-4">
            <Bell size={20} className="text-red-400" />
            <h2 className="text-lg font-semibold text-white">Recent Alarms</h2>
          </div>
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-slate-800 text-left text-slate-400">
                  <th className="pb-2 pr-4 font-medium">Tag</th>
                  <th className="pb-2 pr-4 font-medium">Severity</th>
                  <th className="pb-2 pr-4 font-medium">Value</th>
                  <th className="pb-2 pr-4 font-medium">Message</th>
                  <th className="pb-2 font-medium">Time</th>
                </tr>
              </thead>
              <tbody>
                {recentAlarms.slice(0, 10).map((alarm) => (
                  <tr
                    key={alarm.id}
                    className="border-b border-slate-800/40 last:border-0"
                  >
                    <td className="py-2.5 pr-4 font-medium text-white">
                      {alarm.tagId}
                    </td>
                    <td className="py-2.5 pr-4">
                      <span
                        className={`inline-flex rounded-full px-2 py-0.5 text-[10px] font-semibold ${
                          alarm.severity === "Critical"
                            ? "bg-red-500/10 text-red-400"
                            : alarm.severity === "Warning"
                              ? "bg-amber-500/10 text-amber-400"
                              : "bg-blue-500/10 text-blue-400"
                        }`}
                      >
                        {alarm.severity}
                      </span>
                    </td>
                    <td className="py-2.5 pr-4 text-slate-300">
                      {Number.isFinite(alarm.valueAtTrigger)
                        ? alarm.valueAtTrigger.toFixed(2)
                        : "—"}
                    </td>
                    <td className="py-2.5 pr-4 text-slate-400 max-w-xs truncate">
                      {alarm.ruleName}
                    </td>
                    <td className="py-2.5 text-slate-500 whitespace-nowrap">
                      {new Date(alarm.triggeredAt).toLocaleTimeString()}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* Bottom: Gateway status footer */}
      {status && (
        <div className="rounded-2xl border border-slate-800/60 bg-slate-900/60 p-4 backdrop-blur-sm">
          <div className="flex flex-wrap items-center gap-4 text-xs text-slate-500 sm:gap-8">
            <div className="flex items-center gap-2">
              <Gauge size={14} className="text-emerald-400" />
              <span>{Number.isFinite(status.ingestRate) ? status.ingestRate.toFixed(0) : "0"} points/sec</span>
            </div>
            <div className="flex items-center gap-2">
              <BarChart3 size={14} className="text-blue-400" />
              <span>{status.configuredTags} tags</span>
            </div>
            <div className="flex items-center gap-2">
              <Clock size={14} className="text-slate-400" />
              <span>Uptime: {status.uptime}</span>
            </div>
            <div className="flex items-center gap-2">
              <span
                className={`h-2 w-2 rounded-full ${
                  connected ? "bg-emerald-400" : "bg-red-400"
                }`}
              />
              <span>{connected ? "System Healthy" : "Connection Lost"}</span>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
