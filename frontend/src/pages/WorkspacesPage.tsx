import { useCallback, useEffect, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { Activity, Bell, Cable, ChartNoAxesCombined, ChevronRight, CircleGauge, Wrench } from "lucide-react";
import { useAuth, type RbacRole } from "../auth/AuthContext";
import { getGatewayStatus } from "@/api/client";
import { getActiveAlarms, type ScadaAlarmEvent } from "@/api/scada";
import { getWorkOrders, type WorkOrder } from "@/api/workorders";
import { useTelemetryConnected, useAlarmStream, useWorkOrderStream } from "@/telemetry/useTelemetry";

interface WorkspaceLink { label: string; to: string; minimum: RbacRole; }
interface Workspace { name: string; purpose: string; minimum: RbacRole; links: WorkspaceLink[]; }

const WORKSPACES: Workspace[] = [
  { name: "Operator", purpose: "Monitor the live process, respond to alarms, and investigate recent behavior.", minimum: "viewer", links: [
    { label: "Open Process", to: "/app/operations/process", minimum: "viewer" },
    { label: "Review Alarms", to: "/app/operations/alarms", minimum: "viewer" },
    { label: "Investigate Trends", to: "/app/operations/trends", minimum: "viewer" },
    { label: "View Shift OEE", to: "/app/analytics/oee", minimum: "viewer" },
  ]},
  { name: "Maintenance", purpose: "Prioritize work, then use tag and communication diagnostics to troubleshoot.", minimum: "operator", links: [
    { label: "Open Work Orders", to: "/app/maintenance/work-orders", minimum: "operator" },
    { label: "Review Alarms", to: "/app/operations/alarms", minimum: "viewer" },
    { label: "Tag Diagnostics", to: "/app/operations/trends", minimum: "viewer" },
    { label: "Communication Diagnostics", to: "/app/system/diagnostics", minimum: "supervisor" },
  ]},
  { name: "Engineering", purpose: "Commission connectivity, engineer tags, and maintain visualization content.", minimum: "supervisor", links: [
    { label: "Devices & Connectivity", to: "/app/engineering/connectivity", minimum: "supervisor" },
    { label: "Tag Engineering", to: "/app/engineering/tags", minimum: "supervisor" },
    { label: "Visualization", to: "/app/engineering/visualization", minimum: "admin" },
    { label: "Commissioning", to: "/app/engineering/commissioning", minimum: "supervisor" },
  ]},
  { name: "Management", purpose: "Review production performance, downtime context, dashboards, and reports.", minimum: "viewer", links: [
    { label: "OEE & Downtime", to: "/app/analytics/oee", minimum: "viewer" },
    { label: "Management Dashboards", to: "/dashboard", minimum: "viewer" },
    { label: "Reports", to: "/app/analytics/reports", minimum: "supervisor" },
  ]},
];

export default function WorkspacesPage() {
  const { hasRole, user } = useAuth();
  const connected = useTelemetryConnected();
  const [alarms, setAlarms] = useState<ScadaAlarmEvent[]>([]);
  const [orders, setOrders] = useState<WorkOrder[]>([]);
  const [gatewayReady, setGatewayReady] = useState<boolean | null>(null);

  const refreshAlarms = useCallback(() => { getActiveAlarms().then(setAlarms).catch(() => setAlarms([])); }, []);
  const refreshOrders = useCallback(() => {
    if (hasRole("operator")) getWorkOrders().then(setOrders).catch(() => setOrders([]));
  }, [hasRole]);

  useEffect(() => {
    refreshAlarms();
    refreshOrders();
    getGatewayStatus().then(() => setGatewayReady(true)).catch(() => setGatewayReady(false));
  }, [refreshAlarms, refreshOrders]);
  useAlarmStream(refreshAlarms);
  useWorkOrderStream(refreshOrders);

  const unacknowledged = alarms.filter((alarm) => alarm.acknowledgedAt == null).length;
  const activeOrders = orders.filter((order) => order.status !== "Closed").length;

  return <div className="space-y-6">
    <div><h1 className="text-2xl font-semibold text-white">Operational Overview</h1><p className="mt-1 text-sm text-gray-400">Live priorities and job-focused entry points for {user?.fullName ?? "this user"}.</p></div>
    <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
      <StatusCard icon={<Activity size={18} />} label="Live Connectivity" value={connected ? "Connected" : "Disconnected"} tone={connected ? "good" : "bad"} />
      <StatusCard icon={<Bell size={18} />} label="Unacknowledged Alarms" value={String(unacknowledged)} tone={unacknowledged > 0 ? "warn" : "good"} />
      {hasRole("operator") && <StatusCard icon={<Wrench size={18} />} label="Active Work Orders" value={String(activeOrders)} tone={activeOrders > 0 ? "warn" : "neutral"} />}
      <StatusCard icon={<CircleGauge size={18} />} label="Gateway API" value={gatewayReady == null ? "Checking" : gatewayReady ? "Available" : "Unavailable"} tone={gatewayReady === false ? "bad" : gatewayReady ? "good" : "neutral"} />
    </div>
    <div className="grid gap-5 xl:grid-cols-2">{WORKSPACES.filter((workspace) => hasRole(workspace.minimum)).map((workspace) => {
      const links = workspace.links.filter((link) => hasRole(link.minimum));
      const Icon = workspace.name === "Operator" ? Activity : workspace.name === "Maintenance" ? Wrench : workspace.name === "Engineering" ? Cable : ChartNoAxesCombined;
      return <section key={workspace.name} className="rounded-xl border border-gray-800 bg-gray-950/60 p-5">
        <div className="flex gap-3"><div className="rounded-lg bg-industrial-600/15 p-2 text-industrial-400"><Icon size={20} /></div><div><h2 className="font-semibold text-white">{workspace.name} Workspace</h2><p className="mt-1 text-sm text-gray-400">{workspace.purpose}</p></div></div>
        <div className="mt-5 grid gap-2 sm:grid-cols-2">{links.map((link) => <Link key={`${workspace.name}-${link.label}`} to={link.to} className="flex min-h-12 items-center justify-between rounded-lg border border-gray-800 bg-gray-900 px-3 text-sm text-gray-200 hover:border-gray-700 hover:bg-gray-800 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-industrial-500"><span>{link.label}</span><ChevronRight size={15} className="text-gray-500" /></Link>)}</div>
      </section>;
    })}</div>
  </div>;
}

function StatusCard({ icon, label, value, tone }: { icon: ReactNode; label: string; value: string; tone: "good" | "warn" | "bad" | "neutral" }) {
  const colors = { good: "text-emerald-400", warn: "text-amber-400", bad: "text-red-400", neutral: "text-gray-300" };
  return <div className="rounded-lg border border-gray-800 bg-gray-950/60 p-4"><div className="flex items-center gap-2 text-xs uppercase tracking-wide text-gray-500">{icon}{label}</div><div className={`mt-2 text-lg font-semibold ${colors[tone]}`}>{value}</div></div>;
}
