import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Link } from "react-router-dom";
import {
  LineChart,
  Line,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  ResponsiveContainer,
} from "recharts";
import {
  Zap,
  Flame,
  Bell,
  Wrench,
  Droplets,
  Gauge,
  Activity,
  HardDrive,
  Clock,
  Cpu,
  Check,
  ChevronRight,
  MemoryStick,
  Users,
} from "lucide-react";
import { getGatewayStatus } from "@/api/client";
import type { GatewayStatus } from "@/api/types";
import {
  getActiveAlarms,
  acknowledgeAlarm,
  type ScadaAlarmEvent,
  type AlarmSeverity,
} from "@/api/scada";
import {
  getWorkOrders,
  type WorkOrder,
  type WorkOrderPriority,
} from "@/api/workorders";
import {
  useTagValue,
  useAlarmStream,
  useWorkOrderStream,
  useTelemetryConnected,
} from "@/telemetry/useTelemetry";
import { useAuth } from "@/auth/AuthContext";
import { useToast } from "@/toast/ToastContext";

// ─────────────────────────────── tag ids + scaling

const TAG = {
  power: "EM_ACTIVE_POWER",
  totalKwh: "EM_TOTAL_KWH",
  steam: "Plant.Boiler1.FIC101_SteamFlow",
  boilerTemp: "Plant.Boiler1.TIC101_Temp",
  pressure: "Plant.Boiler1.PIC101_Pressure",
  burnerMod: "Plant.Boiler1.BURNER1_Modulation",
  feedwater: "Plant.Boiler1.TK101_Level",
  rawWater: "Plant.WaterTreatment.TK201_RawWaterLevel",
  conductivity: "Plant.WaterTreatment.AIT202_Conductivity",
  roFreq: "VFD_ROPUMP_FREQ",
} as const;

// Modbus registers stream raw uint16; the gateway keeps scaling as metadata, so the
// dashboard applies the documented factors for display. OPC UA/MQTT are already in EU.
const SCALE: Record<string, number> = {
  EM_ACTIVE_POWER: 0.1,
  EM_TOTAL_KWH: 1,
  VFD_ROPUMP_FREQ: 0.01,
};

function useScaled(tagId: string): number | null {
  const tv = useTagValue(tagId);
  if (!tv) return null;
  return tv.value * (SCALE[tagId] ?? 1);
}

function fmt(v: number | null, digits = 1): string {
  if (v == null || !Number.isFinite(v)) return "—";
  return v.toLocaleString(undefined, {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  });
}

function formatUptime(uptime: string | undefined | null): string {
  if (!uptime) return "—";
  const m = uptime.match(/^(?:(\d+)\.)?(\d{1,2}):(\d{2}):(\d{2})$/);
  if (!m) return uptime;
  const days = Number(m[1] ?? 0);
  const hrs = Number(m[2]);
  const min = Number(m[3]);
  if (days > 0) return `${days}d ${hrs}h ${min}m`;
  if (hrs > 0) return `${hrs}h ${min}m`;
  return `${min}m`;
}

// ─────────────────────────────── main

export default function Dashboard() {
  const connected = useTelemetryConnected();

  const [status, setStatus] = useState<GatewayStatus | null>(null);
  const [alarms, setAlarms] = useState<ScadaAlarmEvent[]>([]);
  const [orders, setOrders] = useState<WorkOrder[]>([]);

  const loadStatus = useCallback(async () => {
    try {
      setStatus(await getGatewayStatus());
    } catch {
      /* transient */
    }
  }, []);

  const loadAlarms = useCallback(async () => {
    try {
      setAlarms(await getActiveAlarms());
    } catch {
      setAlarms([]);
    }
  }, []);

  const loadOrders = useCallback(async () => {
    try {
      setOrders(await getWorkOrders());
    } catch {
      setOrders([]);
    }
  }, []);

  useEffect(() => {
    loadStatus();
    loadAlarms();
    loadOrders();
    const iv = setInterval(loadStatus, 3000);
    return () => clearInterval(iv);
  }, [loadStatus, loadAlarms, loadOrders]);

  // Live refresh of alarms + work orders when SignalR events arrive.
  useAlarmStream(() => loadAlarms());
  useWorkOrderStream(() => loadOrders());

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-2">
        <div>
          <h2 className="text-xl font-semibold text-white">
            Plant Command Center
          </h2>
          <p className="text-xs text-gray-500">
            Boiler &amp; Water-Treatment Plant — live operational overview
          </p>
        </div>
        <span
          className={`flex items-center gap-1.5 text-xs px-2.5 py-1 rounded-full border ${
            connected
              ? "text-green-400 border-green-800 bg-green-900/20"
              : "text-amber-400 border-amber-800 bg-amber-900/20"
          }`}
        >
          <span
            className={`w-1.5 h-1.5 rounded-full ${connected ? "bg-green-400 animate-pulse" : "bg-amber-400"}`}
          />
          {connected ? "Live" : "Reconnecting"}
        </span>
      </div>

      {/* Row 1 — KPI cards */}
      <KpiRow alarms={alarms} orders={orders} />

      {/* Row 2 — subsystems + dual chart */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-4">
        <div className="space-y-4">
          <BoilerCard />
          <WaterTreatmentCard />
        </div>
        <div className="lg:col-span-2">
          <LiveDualChart />
        </div>
      </div>

      {/* Row 3 — alarms console + work orders */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        <AlarmConsole alarms={alarms} onAck={loadAlarms} />
        <WorkOrderPanel orders={orders} />
      </div>

      {/* Row 4 — process health / system diagnostics */}
      <SystemDiagnosticsCard status={status} />

      {/* Footer — gateway health strip */}
      <HealthFooter status={status} />
    </div>
  );
}

// ─────────────────────────────── Row 1: KPI cards

function KpiRow({
  alarms,
  orders,
}: {
  alarms: ScadaAlarmEvent[];
  orders: WorkOrder[];
}) {
  const power = useScaled(TAG.power);
  const totalKwh = useScaled(TAG.totalKwh);
  const steam = useTagValue(TAG.steam)?.value ?? null;
  const boilerTemp = useTagValue(TAG.boilerTemp)?.value ?? null;

  const critical = alarms.filter((a) => a.severity === "Critical").length;
  const warning = alarms.filter((a) => a.severity === "Warning").length;

  const open = orders.filter((o) => o.status === "Open").length;
  const pending = orders.filter((o) => o.status === "PendingApproval").length;

  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-4">
      <KpiCard
        icon={<Zap size={20} />}
        accent="text-amber-400"
        label="Total Power Consumption"
        value={`${fmt(power)} kW`}
        sub={`${fmt(totalKwh, 0)} kWh cumulative`}
      />
      <KpiCard
        icon={<Flame size={20} />}
        accent="text-orange-400"
        label="Steam Boiler Output"
        value={`${fmt(steam)} t/h`}
        sub={`${fmt(boilerTemp)} °C boiler temp`}
      />
      <KpiCard
        icon={<Bell size={20} />}
        accent={critical > 0 ? "text-red-400" : warning > 0 ? "text-amber-400" : "text-green-400"}
        label="Active Alarms"
        value={String(alarms.length)}
        badges={
          <>
            <Badge className="bg-red-500/15 text-red-400 border-red-500/30">
              {critical} Critical
            </Badge>
            <Badge className="bg-amber-500/15 text-amber-400 border-amber-500/30">
              {warning} High
            </Badge>
          </>
        }
      />
      <KpiCard
        icon={<Wrench size={20} />}
        accent="text-sky-400"
        label="Maintenance &amp; Work Orders"
        value={String(open + pending)}
        badges={
          <>
            <Badge className="bg-slate-500/15 text-slate-300 border-slate-500/30">
              {open} Open
            </Badge>
            <Badge className="bg-amber-500/15 text-amber-400 border-amber-500/30">
              {pending} Pending
            </Badge>
          </>
        }
      />
    </div>
  );
}

function KpiCard({
  icon,
  accent,
  label,
  value,
  sub,
  badges,
}: {
  icon: React.ReactNode;
  accent: string;
  label: string;
  value: string;
  sub?: string;
  badges?: React.ReactNode;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg p-4">
      <div className="flex items-center justify-between">
        <span className="text-[11px] uppercase tracking-wider text-gray-500">
          {label}
        </span>
        <span className={accent}>{icon}</span>
      </div>
      <div className="mt-2 text-3xl font-bold text-white tabular-nums">
        {value}
      </div>
      {sub && <div className="mt-1 text-xs text-gray-500">{sub}</div>}
      {badges && <div className="mt-2 flex gap-1.5">{badges}</div>}
    </div>
  );
}

function Badge({
  children,
  className,
}: {
  children: React.ReactNode;
  className: string;
}) {
  return (
    <span
      className={`px-1.5 py-0.5 rounded-full text-[10px] font-medium border ${className}`}
    >
      {children}
    </span>
  );
}

// ─────────────────────────────── Row 2: subsystem cards

function BoilerCard() {
  const temp = useTagValue(TAG.boilerTemp)?.value ?? null;
  const pressure = useTagValue(TAG.pressure)?.value ?? null;
  const burner = useTagValue(TAG.burnerMod)?.value ?? null;
  const feed = useTagValue(TAG.feedwater)?.value ?? null;

  return (
    <SubsystemCard icon={<Flame size={15} />} title="Steam Boiler 1" accent="text-orange-400">
      <MeterRow label="Boiler Temperature" value={temp} unit="°C" max={180} warn={165} />
      <MeterRow label="Steam Pressure" value={pressure} unit="bar" max={10} warn={9} />
      <MeterRow label="Burner Modulation" value={burner} unit="%" max={100} />
      <MeterRow label="Feedwater Level" value={feed} unit="%" max={100} low={25} />
    </SubsystemCard>
  );
}

function WaterTreatmentCard() {
  const raw = useTagValue(TAG.rawWater)?.value ?? null;
  const cond = useTagValue(TAG.conductivity)?.value ?? null;
  const roFreq = useScaled(TAG.roFreq);

  return (
    <SubsystemCard icon={<Droplets size={15} />} title="Water Treatment" accent="text-sky-400">
      <MeterRow label="Raw Water Level" value={raw} unit="%" max={100} low={15} />
      <MeterRow label="Permeate Conductivity" value={cond} unit="µS/cm" max={50} warn={40} />
      <MeterRow label="RO HP Pump Speed" value={roFreq} unit="Hz" max={60} />
    </SubsystemCard>
  );
}

function SubsystemCard({
  icon,
  title,
  accent,
  children,
}: {
  icon: React.ReactNode;
  title: string;
  accent: string;
  children: React.ReactNode;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg">
      <div className="px-4 py-2.5 border-b border-gray-800 flex items-center gap-2">
        <span className={accent}>{icon}</span>
        <h3 className="text-sm font-semibold text-white">{title}</h3>
      </div>
      <div className="p-4 space-y-3">{children}</div>
    </div>
  );
}

function MeterRow({
  label,
  value,
  unit,
  max,
  warn,
  low,
}: {
  label: string;
  value: number | null;
  unit: string;
  max: number;
  warn?: number;
  low?: number;
}) {
  const pct = value == null ? 0 : Math.max(0, Math.min(100, (value / max) * 100));
  const alarmed =
    value != null && ((warn != null && value >= warn) || (low != null && value <= low));
  const barColor = alarmed
    ? "bg-red-500"
    : pct > 85
      ? "bg-amber-500"
      : "bg-industrial-500";

  return (
    <div>
      <div className="flex items-baseline justify-between text-xs mb-1">
        <span className="text-gray-400">{label}</span>
        <span
          className={`tabular-nums font-medium ${alarmed ? "text-red-400" : "text-gray-100"}`}
        >
          {fmt(value)} <span className="text-gray-500">{unit}</span>
        </span>
      </div>
      <div className="h-1.5 rounded-full bg-gray-800 overflow-hidden">
        <div
          className={`h-full rounded-full transition-all ${barColor}`}
          style={{ width: `${pct}%` }}
        />
      </div>
    </div>
  );
}

// ─────────────────────────────── Row 2: dual live chart

interface ChartPoint {
  ts: number;
  power: number | null;
  steam: number | null;
}

const WINDOW_MS = 15 * 60_000;

function LiveDualChart() {
  const power = useScaled(TAG.power);
  const steam = useTagValue(TAG.steam)?.value ?? null;
  const latest = useRef({ power, steam });
  latest.current = { power, steam };

  const [data, setData] = useState<ChartPoint[]>([]);

  // Sample both live values every 2s into a rolling 15-minute window.
  useEffect(() => {
    const iv = setInterval(() => {
      const now = Date.now();
      setData((prev) =>
        [
          ...prev,
          { ts: now, power: latest.current.power, steam: latest.current.steam },
        ].filter((p) => p.ts >= now - WINDOW_MS),
      );
    }, 2000);
    return () => clearInterval(iv);
  }, []);

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg h-full flex flex-col">
      <div className="px-4 py-2.5 border-b border-gray-800 flex items-center justify-between">
        <h3 className="text-sm font-semibold text-white flex items-center gap-2">
          <Activity size={15} className="text-industrial-500" />
          Live Telemetry — last 15 minutes
        </h3>
        <div className="flex items-center gap-4 text-xs">
          <span className="flex items-center gap-1.5 text-amber-400">
            <span className="w-2 h-0.5 bg-amber-400 inline-block" /> Power kW
          </span>
          <span className="flex items-center gap-1.5 text-cyan-400">
            <span className="w-2 h-0.5 bg-cyan-400 inline-block" /> Steam t/h
          </span>
        </div>
      </div>
      <div className="flex-1 p-3 min-h-[18rem]">
        {data.length < 2 ? (
          <div className="h-full flex items-center justify-center text-gray-600 text-sm">
            Collecting live telemetry…
          </div>
        ) : (
          <ResponsiveContainer width="100%" height="100%">
            <LineChart data={data} margin={{ top: 6, right: 8, left: 0, bottom: 0 }}>
              <CartesianGrid strokeDasharray="3 3" stroke="#1e293b" strokeOpacity={0.6} />
              <XAxis
                dataKey="ts"
                type="number"
                domain={["dataMin", "dataMax"]}
                scale="time"
                tick={{ fontSize: 10, fill: "#64748b" }}
                tickFormatter={(ts: number) =>
                  new Date(ts).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
                }
                axisLine={false}
                tickLine={false}
              />
              <YAxis
                yAxisId="power"
                tick={{ fontSize: 10, fill: "#f59e0b" }}
                axisLine={false}
                tickLine={false}
                width={40}
              />
              <YAxis
                yAxisId="steam"
                orientation="right"
                tick={{ fontSize: 10, fill: "#22d3ee" }}
                axisLine={false}
                tickLine={false}
                width={36}
              />
              <Tooltip
                contentStyle={{
                  background: "#0f172a",
                  border: "1px solid #334155",
                  borderRadius: 6,
                  fontSize: 12,
                }}
                labelFormatter={(ts) => new Date(Number(ts)).toLocaleTimeString()}
                formatter={(v, name) => [
                  `${Number(v).toFixed(1)} ${name === "Power" ? "kW" : "t/h"}`,
                  name,
                ]}
              />
              <Line
                yAxisId="power"
                name="Power"
                type="monotone"
                dataKey="power"
                stroke="#f59e0b"
                strokeWidth={1.8}
                dot={false}
                isAnimationActive={false}
                connectNulls
              />
              <Line
                yAxisId="steam"
                name="Steam"
                type="monotone"
                dataKey="steam"
                stroke="#22d3ee"
                strokeWidth={1.8}
                dot={false}
                isAnimationActive={false}
                connectNulls
              />
            </LineChart>
          </ResponsiveContainer>
        )}
      </div>
    </div>
  );
}

// ─────────────────────────────── Row 3: alarm console

const SEV_BADGE: Record<AlarmSeverity, string> = {
  Critical: "bg-red-500/15 text-red-400 border-red-500/30",
  Warning: "bg-amber-500/15 text-amber-400 border-amber-500/30",
  Info: "bg-sky-500/15 text-sky-400 border-sky-500/30",
};

function AlarmConsole({
  alarms,
  onAck,
}: {
  alarms: ScadaAlarmEvent[];
  onAck: () => void;
}) {
  const { user } = useAuth();
  const { addToast } = useToast();
  const [acking, setAcking] = useState<number | null>(null);

  const recent = useMemo(
    () =>
      [...alarms]
        .sort(
          (a, b) =>
            new Date(b.triggeredAt).getTime() - new Date(a.triggeredAt).getTime(),
        )
        .slice(0, 3),
    [alarms],
  );

  const ack = async (a: ScadaAlarmEvent) => {
    setAcking(a.id);
    try {
      await acknowledgeAlarm(a.id, user?.username);
      addToast("success", "Alarm acknowledged", `'${a.ruleName}' acknowledged.`);
      onAck();
    } catch (e) {
      addToast("error", "Acknowledge failed", e instanceof Error ? e.message : "Error");
    } finally {
      setAcking(null);
    }
  };

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg">
      <div className="px-4 py-2.5 border-b border-gray-800 flex items-center justify-between">
        <h3 className="text-sm font-semibold text-white flex items-center gap-2">
          <Bell size={15} className="text-red-400" />
          Active Alarms
        </h3>
        <Link to="/app/alarms" className="text-xs text-gray-500 hover:text-gray-300 flex items-center">
          Alarm center <ChevronRight size={13} />
        </Link>
      </div>
      {recent.length === 0 ? (
        <div className="px-4 py-8 text-center text-gray-600 text-sm flex flex-col items-center gap-2">
          <Check size={22} className="text-green-500/60" />
          No active alarms — plant nominal.
        </div>
      ) : (
        <ul className="divide-y divide-gray-800">
          {recent.map((a) => {
            const unacked = a.state === "ActiveUnack";
            return (
              <li key={a.id} className="px-4 py-2.5 flex items-center gap-3">
                <Badge className={SEV_BADGE[a.severity]}>{a.severity}</Badge>
                <div className="min-w-0 flex-1">
                  <div className="text-sm text-gray-100 truncate">{a.ruleName}</div>
                  <div className="text-[11px] text-gray-500 font-mono truncate">
                    {a.tagId} · {a.alarmType} · {new Date(a.triggeredAt).toLocaleTimeString()}
                  </div>
                </div>
                {unacked ? (
                  <button
                    onClick={() => ack(a)}
                    disabled={acking === a.id}
                    className="shrink-0 flex items-center gap-1 px-2.5 py-1 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
                  >
                    <Check size={12} /> Ack
                  </button>
                ) : (
                  <span className="shrink-0 text-[11px] text-green-500">✓ Acked</span>
                )}
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}

// ─────────────────────────────── Row 3: work orders

const PRIORITY_RANK: Record<WorkOrderPriority, number> = {
  Critical: 4,
  High: 3,
  Medium: 2,
  Low: 1,
};
const PRIORITY_BADGE: Record<WorkOrderPriority, string> = {
  Critical: "bg-red-500/15 text-red-400 border-red-500/30",
  High: "bg-orange-500/15 text-orange-400 border-orange-500/30",
  Medium: "bg-amber-500/15 text-amber-400 border-amber-500/30",
  Low: "bg-slate-500/15 text-slate-400 border-slate-500/30",
};

function WorkOrderPanel({ orders }: { orders: WorkOrder[] }) {
  const urgent = useMemo(
    () =>
      orders
        .filter((o) => o.status === "Open" || o.status === "PendingApproval")
        .sort((a, b) => PRIORITY_RANK[b.priority] - PRIORITY_RANK[a.priority])
        .slice(0, 3),
    [orders],
  );

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg">
      <div className="px-4 py-2.5 border-b border-gray-800 flex items-center justify-between">
        <h3 className="text-sm font-semibold text-white flex items-center gap-2">
          <Wrench size={15} className="text-sky-400" />
          High-Priority Work Orders
        </h3>
        <Link
          to="/app/maintenance"
          className="text-xs text-gray-500 hover:text-gray-300 flex items-center"
        >
          Maintenance hub <ChevronRight size={13} />
        </Link>
      </div>
      {urgent.length === 0 ? (
        <div className="px-4 py-8 text-center text-gray-600 text-sm">
          No open work orders.
        </div>
      ) : (
        <ul className="divide-y divide-gray-800">
          {urgent.map((o) => (
            <li key={o.id}>
              <Link
                to="/app/maintenance"
                className="px-4 py-2.5 flex items-center gap-3 hover:bg-gray-800/40"
              >
                <Badge className={PRIORITY_BADGE[o.priority]}>{o.priority}</Badge>
                <div className="min-w-0 flex-1">
                  <div className="text-sm text-gray-100 truncate">{o.title}</div>
                  <div className="text-[11px] text-gray-500 truncate">
                    {o.status === "PendingApproval" ? "Pending Approval" : o.status}
                    {o.assignedToUserId ? ` · ${o.assignedToUserId}` : " · unassigned"}
                  </div>
                </div>
                <ChevronRight size={14} className="text-gray-600 shrink-0" />
              </Link>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

// ─────────────────────────────── Footer: gateway health strip

const HEALTH_DOT: Record<string, string> = {
  Healthy: "bg-green-400",
  Degraded: "bg-amber-400",
  Faulted: "bg-red-400",
  Stopped: "bg-gray-500",
};

function HealthFooter({ status }: { status: GatewayStatus | null }) {
  const adapters = status?.adapterHealths ?? [];
  const running = adapters.filter((a) => a.health !== "Stopped");
  const healthy = running.filter((a) => a.health === "Healthy").length;

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-2.5 flex items-center gap-6 flex-wrap text-xs">
      <span className="text-[10px] uppercase tracking-wider text-gray-600 flex items-center gap-1.5">
        <Cpu size={13} /> Gateway Health
      </span>
      <FooterStat icon={<Activity size={13} />} label="Ingest" value={status ? `${status.ingestRate}/s` : "—"} />
      <FooterStat icon={<HardDrive size={13} />} label="Disk" value={status ? `${status.diskUsagePercent}%` : "—"} />
      <FooterStat icon={<Clock size={13} />} label="Uptime" value={formatUptime(status?.uptime)} />
      <FooterStat
        icon={<Gauge size={13} />}
        label="Records"
        value={status ? status.sensorDataCount.toLocaleString() : "—"}
      />
      <div className="flex items-center gap-2 ml-auto flex-wrap">
        <span
          className={`px-2 py-0.5 rounded-full text-[11px] font-medium border ${
            running.length > 0 && healthy === running.length
              ? "text-green-400 border-green-800 bg-green-900/20"
              : "text-amber-400 border-amber-800 bg-amber-900/20"
          }`}
        >
          {healthy}/{running.length} Healthy
        </span>
        {running.map((a) => (
          <span
            key={a.instanceName}
            title={`${a.instanceName} — ${a.health}`}
            className="flex items-center gap-1 text-gray-400"
          >
            <span className={`w-1.5 h-1.5 rounded-full ${HEALTH_DOT[a.health] ?? "bg-gray-500"}`} />
            {a.adapterType}
          </span>
        ))}
      </div>
    </div>
  );
}

function FooterStat({
  icon,
  label,
  value,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
}) {
  return (
    <span className="flex items-center gap-1.5 text-gray-400">
      <span className="text-gray-600">{icon}</span>
      <span className="text-gray-500">{label}</span>
      <span className="text-gray-100 font-medium tabular-nums">{value}</span>
    </span>
  );
}

// ─────────────────────────────── Row 4: System diagnostics (process health)

function formatBytes(bytes: number | undefined | null): string {
  if (bytes == null || bytes <= 0) return "—";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let v = bytes;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i += 1;
  }
  return `${v.toFixed(v >= 100 || i === 0 ? 0 : 1)} ${units[i]}`;
}

/** CPU/RAM için renk eşiği: düşük yeşil, orta amber, yüksek kırmızı. */
function loadColor(pct: number): string {
  if (pct >= 85) return "bg-red-500";
  if (pct >= 60) return "bg-amber-500";
  return "bg-green-500";
}

function SystemDiagnosticsCard({ status }: { status: GatewayStatus | null }) {
  const cpu = status?.cpuUsagePercent ?? null;
  const disk = status?.diskUsagePercent ?? null;

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg p-4">
      <div className="flex items-center gap-1.5 mb-3">
        <Cpu size={14} className="text-industrial-300" />
        <h3 className="text-xs uppercase tracking-wider text-gray-400 font-medium">
          System Diagnostics
        </h3>
        <span className="text-[10px] text-gray-600 ml-1">process health · 3s</span>
      </div>

      <div className="grid grid-cols-2 sm:grid-cols-3 xl:grid-cols-6 gap-4">
        <DiagMeter
          icon={<Cpu size={14} />}
          label="CPU"
          value={cpu != null ? `${cpu.toFixed(1)}%` : "—"}
          pct={cpu}
        />
        <DiagStat
          icon={<MemoryStick size={14} />}
          label="RAM (RSS)"
          value={formatBytes(status?.workingSetBytes)}
          sub={`heap ${formatBytes(status?.managedMemoryBytes)}`}
        />
        <DiagMeter
          icon={<HardDrive size={14} />}
          label="Disk"
          value={disk != null ? `${disk.toFixed(0)}%` : "—"}
          pct={disk}
        />
        <DiagStat
          icon={<Users size={14} />}
          label="Live clients"
          value={status ? String(status.activeConnections) : "—"}
          sub="SignalR"
        />
        <DiagStat
          icon={<Activity size={14} />}
          label="Threads"
          value={status ? String(status.threadCount) : "—"}
          sub={`GC2 ×${status?.gen2Collections ?? 0}`}
        />
        <DiagStat
          icon={<Clock size={14} />}
          label="Uptime"
          value={formatUptime(status?.uptime)}
          sub={`${status ? status.ingestRate : "—"}/s ingest`}
        />
      </div>
    </div>
  );
}

function DiagMeter({
  icon,
  label,
  value,
  pct,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
  pct: number | null;
}) {
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-center gap-1.5 text-gray-500 text-xs">
        <span className="text-gray-600">{icon}</span>
        {label}
      </div>
      <div className="text-lg font-semibold text-gray-100 tabular-nums leading-none">
        {value}
      </div>
      <div className="h-1.5 rounded-full bg-gray-800 overflow-hidden">
        <div
          className={`h-full rounded-full transition-all ${loadColor(pct ?? 0)}`}
          style={{ width: `${Math.min(100, Math.max(0, pct ?? 0))}%` }}
        />
      </div>
    </div>
  );
}

function DiagStat({
  icon,
  label,
  value,
  sub,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
  sub?: string;
}) {
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex items-center gap-1.5 text-gray-500 text-xs">
        <span className="text-gray-600">{icon}</span>
        {label}
      </div>
      <div className="text-lg font-semibold text-gray-100 tabular-nums leading-none">
        {value}
      </div>
      {sub && <div className="text-[11px] text-gray-600 tabular-nums">{sub}</div>}
    </div>
  );
}
