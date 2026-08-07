// =====================================================
// EdgeGateway — Technical Panel Layout (Sidebar + Header)
// =====================================================

import { useState } from "react";
import { NavLink, Outlet } from "react-router-dom";
import AlarmBanner from "@/components/AlarmBanner";
import ThemeToggle from "@/components/ThemeToggle";
import {
  useTelemetryBridge,
  useTelemetryConnected,
} from "@/telemetry/useTelemetry";
import {
  Gauge,
  Tags,
  Cable,
  LayoutDashboard,
  LayoutTemplate,
  MonitorPlay,
  Presentation,
  Bell,
  Settings,
  ChevronLeft,
  ChevronRight,
  Activity,
  Wifi,
  WifiOff,
  Loader2,
  Radio,
  Brain,
} from "lucide-react";

const navigation = [
  { to: "/app", label: "Dashboard", icon: Gauge, end: true },
  { to: "/app/tags", label: "Tags", icon: Tags },
  { to: "/app/adapters", label: "Adapters", icon: Cable },
  { to: "/app/live", label: "Live", icon: Radio },
  { to: "/app/scada/designer", label: "SCADA Design", icon: LayoutDashboard },
  { to: "/app/scada/runtime", label: "SCADA Runtime", icon: MonitorPlay },
  { to: "/app/dashboard/designer", label: "Exec Design", icon: LayoutTemplate },
  { to: "/app/dashboard/runtime", label: "Exec Runtime", icon: Presentation },
  { to: "/app/alarms", label: "Alarms", icon: Bell },
  { to: "/app/ai", label: "AI Ops", icon: Brain },
  { to: "/app/settings", label: "Settings", icon: Settings },
];

export default function AppLayout() {
  const [collapsed, setCollapsed] = useState(false);
  // Uygulama genelinde TEK SignalR bağlantısı: telemetri + alarm olayları.
  useTelemetryBridge();
  const connected = useTelemetryConnected();
  const reconnecting = false;

  return (
    <div className="flex h-screen overflow-hidden bg-background">
      {/* Sidebar */}
      <aside
        className={`flex flex-col bg-gray-950 text-gray-200 transition-all duration-200 ${
          collapsed ? "w-16" : "w-60"
        }`}
      >
        {/* Brand */}
        <div className="flex items-center justify-between h-14 px-4 border-b border-gray-800">
          {!collapsed && (
            <span className="text-sm font-semibold tracking-tight text-white">
              EdgeGateway
            </span>
          )}
          <button
            onClick={() => setCollapsed((c) => !c)}
            className="p-1 rounded hover:bg-gray-800 text-gray-400"
            aria-label="Toggle sidebar"
          >
            {collapsed ? <ChevronRight size={16} /> : <ChevronLeft size={16} />}
          </button>
        </div>

        {/* Nav items */}
        <nav className="flex-1 py-3 space-y-0.5 px-2">
          {navigation.map(({ to, label, icon: Icon, end }) => (
            <NavLink
              key={to}
              to={to}
              end={end}
              className={({ isActive }) =>
                `flex items-center gap-3 px-3 py-2 rounded-md text-sm transition-colors ${
                  isActive
                    ? "bg-gray-800 text-white"
                    : "text-gray-400 hover:bg-gray-800/60 hover:text-gray-200"
                }`
              }
            >
              <Icon size={18} />
              {!collapsed && <span>{label}</span>}
            </NavLink>
          ))}
        </nav>

        {/* Footer: theme toggle + connection status */}
        <div className="px-2 py-2 border-t border-gray-800 space-y-1">
          <ThemeToggle collapsed={collapsed} />
          <div className="px-1 pt-1 text-xs text-gray-500">
            <div className="flex items-center gap-2">
              {connected ? (
                <Wifi size={14} className="text-industrial-500" />
              ) : reconnecting ? (
                <Loader2 size={14} className="animate-spin text-yellow-400" />
              ) : (
                <WifiOff size={14} className="text-red-400" />
              )}
              {!collapsed && (
                <span>
                  {connected
                    ? "Live Connected"
                    : reconnecting
                      ? "Reconnecting..."
                      : "Disconnected"}
                </span>
              )}
            </div>
          </div>
        </div>
      </aside>

      {/* Main content area */}
      <div className="flex-1 flex flex-col overflow-hidden">
        {/* Top bar */}
        <header className="h-14 border-b bg-card flex items-center justify-between px-6 shrink-0">
          <div className="flex items-center gap-3">
            <Activity size={18} className="text-industrial-500" />
            <span className="text-sm font-medium text-muted-foreground">
              Technical Panel
            </span>
          </div>
        </header>

        {/* Page content */}
        <main className="flex-1 overflow-y-auto p-6">
          <Outlet />
          {/* Onaylanmamış aktif alarmlar için kalıcı band. */}
          <AlarmBanner />
        </main>
      </div>
    </div>
  );
}
