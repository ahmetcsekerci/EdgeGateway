import { useEffect, useRef, useState, useCallback } from "react";
import { useEdgeSignalR } from "@/hooks/useEdgeSignalR";
import { getTagSnapshots } from "@/api/client";
import type { TagValue, TagSnapshot } from "@/api/types";
import { Activity, Wifi, WifiOff, Loader2, Gauge } from "lucide-react";

const MAX_POINTS = 200;

function qualityLabel(q: number): { label: string; color: string } {
  if (q === 192) return { label: "Good", color: "text-green-400" };
  if (q === 1) return { label: "Uncertain", color: "text-yellow-400" };
  return { label: "Bad", color: "text-red-400" };
}

export default function LivePage() {
  const [snapshots, setSnapshots] = useState<TagSnapshot[]>([]);
  const [snapError, setSnapError] = useState<string | null>(null);
  const [series, setSeries] = useState<
    Map<string, { v: number; ts: number }[]>
  >(new Map());
  const [tagFilter, setTagFilter] = useState("");
  const [animFrame, setAnimFrame] = useState(0);
  const canvasRef = useRef<HTMLCanvasElement>(null);

  const onTagValue = useCallback((tv: TagValue) => {
    setSeries((prev) => {
      const next = new Map(prev);
      const arr = next.get(tv.tagId) ?? [];
      const newArr = [...arr, { v: tv.value, ts: Date.now() }].slice(
        -MAX_POINTS,
      );
      next.set(tv.tagId, newArr);
      return next;
    });
  }, []);

  const { connected, reconnecting } = useEdgeSignalR(onTagValue);

  // Fetch initial snapshots
  useEffect(() => {
    let cancelled = false;
    const load = async () => {
      try {
        const s = await getTagSnapshots();
        if (!cancelled) {
          setSnapshots(s);
          setSnapError(null);
        }
      } catch (e) {
        if (!cancelled)
          setSnapError(
            e instanceof Error ? e.message : "Snapshot fetch failed",
          );
      }
    };
    load();
    const iv = setInterval(load, 3000);
    return () => {
      cancelled = true;
      clearInterval(iv);
    };
  }, []);

  // Canvas animation loop
  useEffect(() => {
    let id: number;
    const draw = () => {
      const canvas = canvasRef.current;
      if (!canvas) {
        id = requestAnimationFrame(draw);
        return;
      }
      const ctx = canvas.getContext("2d");
      if (!ctx) {
        id = requestAnimationFrame(draw);
        return;
      }

      const rect = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      if (
        canvas.width !== rect.width * dpr ||
        canvas.height !== rect.height * dpr
      ) {
        canvas.width = rect.width * dpr;
        canvas.height = rect.height * dpr;
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
      }

      const w = rect.width;
      const h = rect.height;

      // Dark background
      ctx.fillStyle = "#0f172a";
      ctx.fillRect(0, 0, w, h);

      const q = tagFilter.toLowerCase();
      const entries = Array.from(series.entries()).filter(
        ([id]) => !q || id.toLowerCase().includes(q),
      );

      if (entries.length === 0) {
        ctx.fillStyle = "#6b7280";
        ctx.font = "13px monospace";
        ctx.textAlign = "center";
        ctx.fillText("Waiting for tag value updates...", w / 2, h / 2);
        id = requestAnimationFrame(draw);
        return;
      }

      const colors = [
        "#06b6d4",
        "#f97316",
        "#22c55e",
        "#e11d48",
        "#a855f7",
        "#facc15",
        "#3b82f6",
        "#ec4899",
      ];
      const margin = { top: 20, right: 20, bottom: 30, left: 50 };
      const pw = w - margin.left - margin.right;
      const ph = h - margin.top - margin.bottom;

      // Find global min/max across all visible series
      let gMin = Infinity;
      let gMax = -Infinity;

      for (const [, pts] of entries) {
        for (const p of pts) {
          if (p.v < gMin) gMin = p.v;
          if (p.v > gMax) gMax = p.v;
        }
      }
      if (gMin === gMax) {
        gMin -= 1;
        gMax += 1;
      }
      const range = gMax - gMin;

      // Draw grid
      ctx.strokeStyle = "#1e293b";
      ctx.lineWidth = 0.5;
      for (let i = 0; i <= 4; i++) {
        const y = margin.top + (ph / 4) * i;
        ctx.beginPath();
        ctx.moveTo(margin.left, y);
        ctx.lineTo(w - margin.right, y);
        ctx.stroke();
        const val = gMax - (range / 4) * i;
        ctx.fillStyle = "#64748b";
        ctx.font = "10px monospace";
        ctx.textAlign = "right";
        ctx.fillText(val.toFixed(2), margin.left - 6, y + 3);
      }

      // Draw series
      for (let si = 0; si < entries.length; si++) {
        const [, pts] = entries[si];
        if (pts.length < 2) continue;
        ctx.strokeStyle = colors[si % colors.length];
        ctx.lineWidth = 1.5;
        ctx.beginPath();
        const now = Date.now();
        const tMin = now - 60_000; // last 60 seconds window

        let firstPoint = true;
        for (const p of pts) {
          const x = margin.left + ((p.ts - tMin) / 60_000) * pw;
          const y = margin.top + ph - ((p.v - gMin) / range) * ph;
          if (x < margin.left) continue;
          if (firstPoint) {
            ctx.moveTo(Math.max(margin.left, x), y);
            firstPoint = false;
          } else {
            ctx.lineTo(x, y);
          }
        }
        ctx.stroke();
      }

      // Draw x-axis labels (time ticks)
      ctx.fillStyle = "#64748b";
      ctx.font = "10px monospace";
      ctx.textAlign = "center";
      for (let i = 0; i <= 4; i++) {
        const x = margin.left + (pw / 4) * i;
        const secs = -60 + (60 / 4) * i;
        ctx.fillText(`${secs}s`, x, h - margin.bottom + 14);
      }

      id = requestAnimationFrame(draw);
    };
    id = requestAnimationFrame(draw);
    return () => cancelAnimationFrame(id);
  }, [series, tagFilter, animFrame]);

  // Force canvas re-render every 50ms to stay live
  useEffect(() => {
    const iv = setInterval(() => setAnimFrame((f) => f + 1), 50);
    return () => clearInterval(iv);
  }, []);

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Activity size={20} className="text-industrial-500" />
          Live Data Stream
        </h2>
        <div className="flex items-center gap-2 text-xs">
          {connected ? (
            <span className="flex items-center gap-1 text-green-400">
              <Wifi size={12} /> Live
            </span>
          ) : reconnecting ? (
            <span className="flex items-center gap-1 text-yellow-400">
              <Loader2 size={12} className="animate-spin" /> Reconnecting
            </span>
          ) : (
            <span className="flex items-center gap-1 text-red-400">
              <WifiOff size={12} /> Disconnected
            </span>
          )}
          <input
            type="text"
            placeholder="Filter tags..."
            value={tagFilter}
            onChange={(e) => setTagFilter(e.target.value)}
            className="px-2 py-1 rounded bg-gray-900 border border-gray-700 text-xs text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600 w-32"
          />
        </div>
      </div>

      {/* Real-time Canvas Chart */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <canvas
          ref={canvasRef}
          className="w-full h-64 sm:h-80"
          style={{ display: "block" }}
        />
      </div>

      {/* Snapshots Table */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="px-4 py-3 border-b border-gray-800 flex items-center gap-2">
          <Gauge size={16} className="text-industrial-500" />
          <h3 className="text-sm font-semibold text-white">Tag Snapshots</h3>
          <span className="text-xs text-gray-500">
            ({snapshots.length} tags)
          </span>
        </div>
        {snapError && (
          <div className="px-4 py-2 text-red-400 text-xs">{snapError}</div>
        )}
        <div className="overflow-x-auto max-h-64 overflow-y-auto">
          <table className="w-full text-sm">
            <thead className="sticky top-0 bg-gray-950 text-gray-400 text-left">
              <tr>
                <th className="px-4 py-2 font-medium">Tag ID</th>
                <th className="px-4 py-2 font-medium">Name</th>
                <th className="px-4 py-2 font-medium">Value</th>
                <th className="px-4 py-2 font-medium">Quality</th>
                <th className="px-4 py-2 font-medium">Last Update</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-800">
              {snapshots
                .filter(
                  (s) =>
                    !tagFilter ||
                    s.tagId.toLowerCase().includes(tagFilter.toLowerCase()),
                )
                .map((s) => {
                  const q = qualityLabel(s.lastQuality);
                  return (
                    <tr key={s.tagId} className="hover:bg-gray-800/40">
                      <td className="px-4 py-1.5 text-white font-mono text-xs">
                        {s.tagId}
                      </td>
                      <td className="px-4 py-1.5 text-gray-200 text-xs">
                        {s.tagName || "—"}
                      </td>
                      <td className="px-4 py-1.5 text-white font-mono text-xs">
                        {s.lastValue != null ? s.lastValue.toFixed(4) : "—"}
                      </td>
                      <td
                        className={`px-4 py-1.5 text-xs font-medium ${q.color}`}
                      >
                        {q.label}
                      </td>
                      <td className="px-4 py-1.5 text-gray-500 text-xs font-mono">
                        {s.lastTimestamp
                          ? new Date(s.lastTimestamp).toLocaleTimeString()
                          : "—"}
                      </td>
                    </tr>
                  );
                })}
            </tbody>
          </table>
          {snapshots.filter(
            (s) =>
              !tagFilter ||
              s.tagId.toLowerCase().includes(tagFilter.toLowerCase()),
          ).length === 0 && (
            <div className="px-4 py-6 text-center text-gray-500 text-xs">
              No snapshots match the filter.
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
