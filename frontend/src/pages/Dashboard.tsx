import { useEffect, useState } from "react";
import { getGatewayStatus } from "@/api/client";
import type { GatewayStatus } from "@/api/types";
import { Cpu, HardDrive, Activity, Radio, AlertTriangle } from "lucide-react";

/**
 * Backend uptime'ı "dd.hh:mm:ss" (TimeSpan) biçiminde gönderir.
 * Örn. "02.05:14:09" → "2d 5h 14m", "00.00:03:21" → "3m".
 */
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

const healthColor: Record<string, string> = {
  Healthy: "text-green-400",
  Degraded: "text-yellow-400",
  Faulted: "text-red-400",
  Stopped: "text-gray-500",
};

export default function Dashboard() {
  const [status, setStatus] = useState<GatewayStatus | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    const poll = async () => {
      try {
        const s = await getGatewayStatus();
        if (!cancelled) {
          setStatus(s);
          setError(null);
        }
      } catch (e) {
        if (!cancelled)
          setError(e instanceof Error ? e.message : "Fetch failed");
      }
    };
    poll();
    const iv = setInterval(poll, 2000);
    return () => {
      cancelled = true;
      clearInterval(iv);
    };
  }, []);

  if (error && !status) {
    return (
      <div className="flex items-center justify-center h-full">
        <div className="text-red-400 flex items-center gap-2">
          <AlertTriangle size={20} />
          <span>{error}</span>
        </div>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      <h2 className="text-xl font-semibold text-white">Gateway Dashboard</h2>

      {/* Top stat cards */}
      <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4">
        <StatCard
          icon={<Cpu size={20} />}
          label="Ingest Rate"
          value={status ? `${status.ingestRate}/s` : "—"}
          sub={
            status
              ? `${status.enabledTags} / ${status.configuredTags} tags enabled`
              : ""
          }
        />
        <StatCard
          icon={<Activity size={20} />}
          label="Channel Depth"
          value={
            status
              ? `${status.pendingChannelItems} / ${status.channelCapacity}`
              : "—"
          }
          sub={status ? `${status.sensorDataCount} records stored` : ""}
        />
        <StatCard
          icon={<HardDrive size={20} />}
          label="Disk"
          value={status ? `${status.diskUsagePercent}%` : "—"}
          sub="usage"
        />
        <StatCard
          icon={<Cpu size={20} />}
          label="Uptime"
          value={status ? formatUptime(status.uptime) : "—"}
          sub=""
        />
      </div>

      {/* Adapter health table */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white flex items-center gap-2">
            <Radio size={16} className="text-industrial-500" />
            Adapter Health
          </h3>
        </div>
        {status && (status.adapterHealths?.length ?? 0) > 0 ? (
          <table className="w-full text-sm">
            <thead className="bg-gray-950 text-gray-400 text-left">
              <tr>
                <th className="px-4 py-2 font-medium">Adapter</th>
                <th className="px-4 py-2 font-medium">Type</th>
                <th className="px-4 py-2 font-medium">Health</th>
                <th className="px-4 py-2 font-medium">Tags</th>
                <th className="px-4 py-2 font-medium">Last Read</th>
                <th className="px-4 py-2 font-medium">Reads (OK/Fail)</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-800">
              {status.adapterHealths.map((a) => (
                <tr key={a.instanceName} className="hover:bg-gray-800/40">
                  <td className="px-4 py-2 text-white font-mono text-xs">
                    {a.instanceName}
                  </td>
                  <td className="px-4 py-2 text-gray-400">{a.adapterType}</td>
                  <td
                    className={`px-4 py-2 font-medium ${healthColor[a.health] ?? ""}`}
                  >
                    {a.health}
                  </td>
                  <td className="px-4 py-2 text-gray-400">
                    {a.subscribedTags}
                  </td>
                  <td className="px-4 py-2 text-gray-500 text-xs font-mono">
                    {a.lastSuccessfulRead
                      ? new Date(a.lastSuccessfulRead).toLocaleTimeString()
                      : "—"}
                  </td>
                  <td className="px-4 py-2 text-gray-400">
                    {a.successfulReadCount} / {a.failedReadCount}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <div className="px-4 py-6 text-gray-500 text-sm text-center">
            No adapters running.
          </div>
        )}
      </div>
    </div>
  );
}

function StatCard({
  icon,
  label,
  value,
  sub,
}: {
  icon: React.ReactNode;
  label: string;
  value: string;
  sub: string;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg p-4 flex items-start gap-3">
      <div className="text-industrial-500 mt-0.5">{icon}</div>
      <div>
        <div className="text-xs text-gray-500 uppercase tracking-wider">
          {label}
        </div>
        <div className="text-lg font-semibold text-white">{value}</div>
        {sub && <div className="text-xs text-gray-600">{sub}</div>}
      </div>
    </div>
  );
}
