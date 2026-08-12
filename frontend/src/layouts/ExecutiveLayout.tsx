// =====================================================
// EdgeGateway — Executive Layout (CEO / Manager View)
// =====================================================

import { NavLink, Outlet } from "react-router-dom";
import {
  LayoutDashboard,
  Bell,
  Factory,
  ArrowLeft,
  Loader2,
  WifiOff,
} from "lucide-react";
import { useEdgeSignalR } from "@/hooks/useEdgeSignalR";
import ThemeToggle from "@/components/ThemeToggle";

const navItems = [
  { to: "/dashboard", label: "Overview", icon: LayoutDashboard, end: true },
  { to: "/app/analytics/oee", label: "OEE & Downtime", icon: Factory },
  { to: "/app/operations/alarms", label: "Alarms", icon: Bell },
  { to: "/app", label: "Product Workspace", icon: ArrowLeft },
];

export default function ExecutiveLayout() {
  const { connected, reconnecting } = useEdgeSignalR();

  return (
    <div className="min-h-screen bg-gradient-to-br from-slate-950 via-slate-900 to-slate-950 text-slate-100">
      {/* Top navigation bar */}
      <header className="sticky top-0 z-40 border-b border-slate-800/60 bg-slate-950/80 backdrop-blur-xl">
        <div className="mx-auto flex h-16 max-w-[1440px] items-center justify-between px-6">
          <div className="flex items-center gap-8">
            {/* Brand */}
            <div className="flex items-center gap-3">
              <div className="flex h-9 w-9 items-center justify-center rounded-lg bg-gradient-to-br from-emerald-500 to-teal-600 shadow-lg shadow-emerald-500/20">
                <Factory size={18} className="text-white" />
              </div>
              <div>
                <span className="text-base font-semibold tracking-tight text-white">
                  EdgeGateway
                </span>
                <span className="ml-2 rounded-full bg-emerald-500/10 px-2 py-0.5 text-[10px] font-medium text-emerald-400">
                  MANAGEMENT
                </span>
              </div>
            </div>

            {/* Navigation links */}
            <nav className="hidden items-center gap-1 md:flex">
              {navItems.map(({ to, label, icon: Icon, end }) => (
                <NavLink
                  key={to}
                  to={to}
                  end={end}
                  className={({ isActive }) =>
                    `flex items-center gap-2 rounded-lg px-3 py-2 text-sm font-medium transition-all ${
                      isActive
                        ? "bg-slate-800 text-white shadow-sm"
                        : "text-slate-400 hover:bg-slate-800/50 hover:text-slate-200"
                    }`
                  }
                >
                  <Icon size={16} />
                  {label}
                </NavLink>
              ))}
            </nav>
          </div>

          {/* Right side: theme toggle + connection status */}
          <div className="flex items-center gap-3">
            <ThemeToggle compact />
            <div className="flex items-center gap-2 rounded-full bg-slate-800/60 px-3 py-1.5 text-xs">
              {connected ? (
                <>
                  <span className="relative flex h-2 w-2">
                    <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-emerald-400 opacity-75" />
                    <span className="relative inline-flex h-2 w-2 rounded-full bg-emerald-500" />
                  </span>
                  <span className="text-emerald-400">Live</span>
                </>
              ) : reconnecting ? (
                <>
                  <Loader2 size={12} className="animate-spin text-yellow-400" />
                  <span className="text-yellow-400">Reconnecting</span>
                </>
              ) : (
                <>
                  <WifiOff size={12} className="text-red-400" />
                  <span className="text-red-400">Offline</span>
                </>
              )}
            </div>
          </div>
        </div>
      </header>

      {/* Mobile bottom navigation */}
      <nav className="fixed bottom-0 left-0 right-0 z-40 border-t border-slate-800/60 bg-slate-950/90 backdrop-blur-xl md:hidden">
        <div className="flex items-center justify-around py-2">
          {navItems.map(({ to, label, icon: Icon, end }) => (
            <NavLink
              key={to}
              to={to}
              end={end}
              className={({ isActive }) =>
                `flex flex-col items-center gap-1 px-3 py-1 text-[11px] transition-colors ${
                  isActive ? "text-emerald-400" : "text-slate-500"
                }`
              }
            >
              <Icon size={20} />
              <span>{label}</span>
            </NavLink>
          ))}
        </div>
      </nav>

      {/* Main content */}
      <main className="mx-auto max-w-[1440px] px-4 pb-24 pt-6 md:px-6 md:pb-8 md:pt-8">
        <Outlet />
      </main>
    </div>
  );
}
