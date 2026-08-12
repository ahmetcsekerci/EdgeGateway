import { useMemo, useState } from "react";
import { NavLink, Outlet, useLocation, useNavigate } from "react-router-dom";
import AlarmBanner from "@/components/AlarmBanner";
import ThemeToggle from "@/components/ThemeToggle";
import NotificationCenter from "@/components/NotificationCenter";
import { useAuth, roleBadge } from "@/auth/AuthContext";
import { useTelemetryBridge, useTelemetryConnected } from "@/telemetry/useTelemetry";
import { PAGE_TITLES, visibleNavigation, type NavigationIcon } from "@/navigation/productNavigation";
import {
  Activity, BarChart3, Bell, Brain, Cable, ChevronLeft, ChevronRight,
  FileBarChart, Gauge, HeartPulse, LayoutDashboard, LogOut, MonitorPlay,
  Radio, Settings, Tags, UserCircle, Wifi, WifiOff, Wrench,
} from "lucide-react";

const ICONS: Record<NavigationIcon, typeof Gauge> = {
  overview: Gauge, process: MonitorPlay, alarms: Bell, trends: Radio,
  connectivity: Cable, tags: Tags, visualization: LayoutDashboard,
  workOrders: Wrench, oee: BarChart3, reports: FileBarChart,
  dashboard: LayoutDashboard, advisory: Brain, gateway: Settings,
  diagnostics: HeartPulse,
  assets: Activity,
};

export default function AppLayout() {
  const [collapsed, setCollapsed] = useState(false);
  const { user, logout } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  useTelemetryBridge();
  const connected = useTelemetryConnected();
  const groups = useMemo(() => visibleNavigation(user?.role ?? "viewer"), [user?.role]);
  const page = PAGE_TITLES[location.pathname] ?? inferPage(location.pathname);

  const handleLogout = () => { logout(); navigate("/login", { replace: true }); };

  return (
    <div className="flex h-screen overflow-hidden bg-background">
      <aside className={`flex shrink-0 flex-col bg-gray-950 text-gray-200 transition-[width] duration-150 ${collapsed ? "w-16" : "w-64"}`}>
        <div className="flex h-14 items-center justify-between border-b border-gray-800 px-4">
          {!collapsed && <span className="text-sm font-semibold tracking-tight text-white">EdgeGateway</span>}
          <button onClick={() => setCollapsed((value) => !value)} className="rounded p-1 text-gray-400 hover:bg-gray-800" aria-label={collapsed ? "Expand sidebar" : "Collapse sidebar"}>
            {collapsed ? <ChevronRight size={16} /> : <ChevronLeft size={16} />}
          </button>
        </div>

        <nav aria-label="Product navigation" className="flex-1 overflow-y-auto px-2 py-3">
          {groups.map((group) => <section key={group.label} className="mb-4">
            {!collapsed && <h2 className="mb-1 px-3 text-[10px] font-semibold uppercase tracking-[0.16em] text-gray-600">{group.label}</h2>}
            <div className="space-y-0.5">{group.items.map(({ to, label, icon, end }) => {
              const Icon = ICONS[icon];
              return <NavLink key={to} to={to} end={end} title={collapsed ? `${group.label} · ${label}` : undefined} className={({ isActive }) => `flex items-center gap-3 rounded-md px-3 py-2 text-sm transition-colors ${isActive ? "bg-industrial-600/20 text-industrial-300 ring-1 ring-inset ring-industrial-600/30" : "text-gray-400 hover:bg-gray-800/70 hover:text-gray-200"}`}>
                <Icon size={18} className="shrink-0" />
                {!collapsed && <span>{label}</span>}
              </NavLink>;
            })}</div>
          </section>)}
        </nav>

        <div className="space-y-1 border-t border-gray-800 px-2 py-2">
          <ThemeToggle collapsed={collapsed} />
          <div title={connected ? "Live data connected" : "Live data disconnected"} className="flex items-center gap-2 rounded px-3 py-2 text-xs text-gray-400">
            {connected ? <Wifi size={14} className="text-emerald-400" /> : <WifiOff size={14} className="text-red-400" />}
            {!collapsed && <span>{connected ? "Live Connected" : "Disconnected"}</span>}
          </div>
        </div>
      </aside>

      <div className="flex min-w-0 flex-1 flex-col overflow-hidden">
        <header className="flex min-h-14 shrink-0 items-center justify-between gap-3 border-b bg-card px-4 md:px-6">
          <div className="flex min-w-0 items-center gap-3">
            <Activity size={18} className="shrink-0 text-industrial-500" />
            <div className="min-w-0">
              <div className="truncate text-[11px] uppercase tracking-wide text-muted-foreground">{page.group}</div>
              <div className="truncate text-sm font-medium text-gray-100">{page.title}</div>
            </div>
          </div>
          {user && <div className="flex items-center gap-2 md:gap-3">
            <NotificationCenter />
            <UserCircle size={20} className="hidden text-gray-400 sm:block" />
            <div className="hidden leading-tight md:block"><div className="text-right text-xs font-medium text-gray-200">{user.fullName}</div><div className="text-right font-mono text-[10px] text-gray-500">@{user.username}</div></div>
            <span className={`hidden rounded-full border px-2 py-0.5 text-[10px] font-medium sm:inline-block ${roleBadge(user.role).className}`}>{roleBadge(user.role).label}</span>
            <button onClick={handleLogout} title="Log out" aria-label="Log out" className="flex items-center gap-1.5 rounded border border-gray-700 px-2.5 py-1.5 text-xs text-gray-400 hover:bg-gray-800 hover:text-white"><LogOut size={14} /><span className="hidden md:inline">Log out</span></button>
          </div>}
        </header>
        <main className="flex-1 overflow-y-auto p-4 md:p-6"><Outlet /><AlarmBanner /></main>
      </div>
    </div>
  );
}

function inferPage(pathname: string): { group: string; title: string } {
  if (pathname.includes("visualization")) return { group: "Engineering", title: "Visualization" };
  if (pathname.includes("tags/")) return { group: "Engineering", title: "Tag Details" };
  if (pathname.includes("org-chart")) return { group: "System", title: "User Organization" };
  return { group: "EdgeGateway", title: "Workspace" };
}
