// =====================================================
// EdgeGateway — Interactive, offline Organization Chart.
//
// Renders the user hierarchy with d3-org-chart (bundled, no external CDN).
// Expand/collapse (per-node buttons + Expand/Collapse All), pan (drag) and
// zoom (wheel + buttons), and a custom node card (avatar, name, role badge,
// email, phone, direct-reports count). Open to ALL roles (Viewer+).
// =====================================================

import { useCallback, useEffect, useRef, useState } from "react";
import { OrgChart } from "d3-org-chart";
import {
  Loader2, AlertTriangle, ZoomIn, ZoomOut, Maximize2,
  ChevronsDownUp, ChevronsUpDown, Network, RefreshCw,
} from "lucide-react";
import { getOrgChart, type OrgChartNode } from "@/api/users";

/** Node shape fed to d3-org-chart (flat parent/child). */
interface ChartNode {
  id: string;
  parentId: string;
  name: string;
  username: string;
  role: string;
  email: string;
  phone: string | null;
  directReportsCount: number;
  isSynthetic?: boolean;
}

const ROLE_COLORS: Record<string, { bg: string; fg: string; label: string }> = {
  admin: { bg: "#7f1d1d", fg: "#fca5a5", label: "Admin" },
  supervisor: { bg: "#78350f", fg: "#fcd34d", label: "Supervisor" },
  operator: { bg: "#1e3a8a", fg: "#93c5fd", label: "Operator" },
  viewer: { bg: "#374151", fg: "#d1d5db", label: "Viewer" },
};

function esc(s: string): string {
  return (s ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return "?";
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

/** Build the flat chart data with a single guaranteed root. */
function buildChartData(nodes: OrgChartNode[]): ChartNode[] {
  const idSet = new Set(nodes.map((n) => n.id));
  const mapped: ChartNode[] = nodes.map((n) => ({
    id: String(n.id),
    parentId: n.managerId != null && idSet.has(n.managerId) ? String(n.managerId) : "",
    name: n.name,
    username: n.username,
    role: n.role,
    email: n.email,
    phone: n.phone,
    directReportsCount: n.directReportsCount,
  }));

  const roots = mapped.filter((n) => n.parentId === "");
  // d3-org-chart requires exactly ONE root. If there are zero or many top-level
  // users, wrap them under a synthetic "Organization" node.
  if (roots.length === 1) return mapped;

  const synthetic: ChartNode = {
    id: "__root__",
    parentId: "",
    name: "Organization",
    username: "",
    role: "",
    email: "",
    phone: null,
    directReportsCount: roots.length,
    isSynthetic: true,
  };
  return [
    synthetic,
    ...mapped.map((n) => (n.parentId === "" ? { ...n, parentId: "__root__" } : n)),
  ];
}

function nodeCardHtml(d: ChartNode): string {
  if (d.isSynthetic) {
    return `
      <div style="height:100%;box-sizing:border-box;display:flex;align-items:center;justify-content:center;
                  background:#0f172a;border:1px solid #334155;border-radius:12px;color:#e2e8f0;
                  font-family:Segoe UI,Arial,sans-serif;font-weight:700;font-size:15px;gap:8px">
        <span style="width:8px;height:8px;border-radius:50%;background:#22c55e;display:inline-block"></span>
        ${esc(d.name)}
      </div>`;
  }
  const rc = ROLE_COLORS[d.role] ?? ROLE_COLORS.viewer;
  const reports = d.directReportsCount > 0
    ? `<span style="position:absolute;top:-10px;right:12px;background:#1f2937;border:1px solid #374151;
         color:#93c5fd;font-size:11px;font-weight:600;padding:2px 8px;border-radius:999px">
         ${d.directReportsCount} report${d.directReportsCount === 1 ? "" : "s"}</span>`
    : "";
  return `
    <div style="position:relative;height:100%;box-sizing:border-box;padding:14px 16px;
                background:#111827;border:1px solid #1f2937;border-left:4px solid ${rc.fg};
                border-radius:12px;color:#e5e7eb;font-family:Segoe UI,Arial,sans-serif;
                box-shadow:0 4px 14px rgba(0,0,0,.25)">
      ${reports}
      <div style="display:flex;align-items:center;gap:12px">
        <div style="flex:none;width:44px;height:44px;border-radius:50%;background:${rc.bg};color:${rc.fg};
                    display:flex;align-items:center;justify-content:center;font-weight:700;font-size:15px">
          ${esc(initials(d.name))}
        </div>
        <div style="min-width:0">
          <div style="font-weight:700;font-size:15px;color:#f9fafb;white-space:nowrap;overflow:hidden;
                      text-overflow:ellipsis">${esc(d.name)}</div>
          <span style="display:inline-block;margin-top:3px;font-size:10px;font-weight:600;letter-spacing:.04em;
                       text-transform:uppercase;color:${rc.fg};background:${rc.bg};padding:1px 8px;border-radius:999px">
            ${esc(rc.label)}</span>
        </div>
      </div>
      <div style="margin-top:10px;font-size:12px;color:#9ca3af;line-height:1.6">
        <div style="white-space:nowrap;overflow:hidden;text-overflow:ellipsis">✉ ${esc(d.email || "—")}</div>
        <div>☎ ${esc(d.phone || "—")}</div>
      </div>
    </div>`;
}

export default function OrgChartPage() {
  const containerRef = useRef<HTMLDivElement | null>(null);
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  const chartRef = useRef<any>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [count, setCount] = useState(0);

  const render = useCallback((data: ChartNode[]) => {
    if (!containerRef.current) return;
    if (!chartRef.current) chartRef.current = new OrgChart();
    chartRef.current
      .container(containerRef.current)
      .data(data)
      .nodeWidth(() => 260)
      .nodeHeight(() => 132)
      .childrenMargin(() => 60)
      .compactMarginBetween(() => 40)
      .compactMarginPair(() => 40)
      .siblingsMargin(() => 30)
      .neighbourMargin(() => 30)
      .nodeContent((d: { data: ChartNode }) => nodeCardHtml(d.data))
      .render();
    chartRef.current.fit();
  }, []);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const raw = await getOrgChart();
      setCount(raw.length);
      render(buildChartData(raw));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Failed to load organization chart");
    } finally {
      setLoading(false);
    }
  }, [render]);

  useEffect(() => {
    load();
    return () => {
      // d3-org-chart owns the container DOM; clear on unmount.
      try {
        chartRef.current?.clear?.();
      } catch {
        /* noop */
      }
      chartRef.current = null;
    };
  }, [load]);

  const ctrl = (fn: string) => () => {
    try {
      chartRef.current?.[fn]?.();
    } catch {
      /* noop */
    }
  };

  const btn =
    "flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-200 border border-gray-700 hover:bg-gray-700";

  return (
    <div className="flex flex-col h-[calc(100vh-3.5rem)] p-4 gap-3">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <div className="flex items-center gap-2">
          <Network size={20} className="text-industrial-500" />
          <h1 className="text-lg font-semibold text-white">Organization Chart</h1>
          <span className="text-xs text-gray-500">({count} people)</span>
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <button className={btn} onClick={ctrl("expandAll")}>
            <ChevronsUpDown size={14} /> Expand All
          </button>
          <button className={btn} onClick={ctrl("collapseAll")}>
            <ChevronsDownUp size={14} /> Collapse All
          </button>
          <div className="w-px h-5 bg-gray-700 mx-1" />
          <button className={btn} onClick={ctrl("zoomIn")} title="Zoom in">
            <ZoomIn size={14} />
          </button>
          <button className={btn} onClick={ctrl("zoomOut")} title="Zoom out">
            <ZoomOut size={14} />
          </button>
          <button className={btn} onClick={ctrl("fit")} title="Reset / fit to screen">
            <Maximize2 size={14} /> Reset View
          </button>
          <button className={btn} onClick={load} title="Reload">
            <RefreshCw size={14} />
          </button>
        </div>
      </div>

      <div className="relative flex-1 rounded-lg border border-gray-800 bg-gray-950 overflow-hidden">
        {loading && (
          <div className="absolute inset-0 z-10 flex items-center justify-center bg-gray-950/70 text-gray-400 gap-2">
            <Loader2 size={18} className="animate-spin" /> Loading organization…
          </div>
        )}
        {error && (
          <div className="absolute inset-0 z-10 flex items-center justify-center">
            <div className="px-4 py-3 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center gap-2">
              <AlertTriangle size={16} /> {error}
            </div>
          </div>
        )}
        {!loading && !error && count === 0 && (
          <div className="absolute inset-0 flex items-center justify-center text-gray-500 text-sm">
            No users to display.
          </div>
        )}
        {/* d3-org-chart renders its SVG canvas into this element */}
        <div ref={containerRef} className="w-full h-full org-chart-canvas" />
      </div>

      <p className="text-[11px] text-gray-500">
        Drag to pan · scroll to zoom · click a node's expand button to reveal or hide direct reports.
      </p>
    </div>
  );
}
