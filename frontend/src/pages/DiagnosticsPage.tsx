import { useCallback, useEffect, useState } from "react";
import {
  Activity,
  AlertTriangle,
  Bell,
  Cable,
  CheckCircle2,
  Clock3,
  Cpu,
  Database,
  HardDrive,
  Layers3,
  Loader2,
  MemoryStick,
  Network,
  RefreshCw,
  Server,
  ShieldCheck,
  Users,
  XCircle,
} from "lucide-react";
import { getDiagnostics } from "@/api/client";
import type {
  DiagnosticsAdapterState,
  DiagnosticsSnapshot,
} from "@/api/types";

function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  const index = Math.min(
    Math.floor(Math.log(bytes) / Math.log(1024)),
    units.length - 1,
  );
  return `${(bytes / 1024 ** index).toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}

function formatDate(value: string | null): string {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "—" : date.toLocaleString();
}

function toneForState(state: string, connected?: boolean): string {
  const normalized = state.toLowerCase();
  if (connected === false || normalized.includes("fault") || normalized.includes("error")) {
    return "border-red-500/30 bg-red-500/10 text-red-300";
  }
  if (normalized.includes("degrad") || normalized.includes("standby")) {
    return "border-amber-500/30 bg-amber-500/10 text-amber-300";
  }
  if (connected === true || normalized.includes("healthy") || normalized.includes("active")) {
    return "border-emerald-500/30 bg-emerald-500/10 text-emerald-300";
  }
  return "border-slate-600 bg-slate-800 text-slate-300";
}

function MetricCard({
  label,
  value,
  detail,
  icon: Icon,
  progress,
}: {
  label: string;
  value: string;
  detail: string;
  icon: typeof Activity;
  progress?: number;
}) {
  const safeProgress = Math.max(0, Math.min(100, progress ?? 0));
  return (
    <div className="rounded-xl border border-slate-800/70 bg-slate-900/60 p-4">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="text-[11px] font-medium uppercase tracking-wider text-slate-500">{label}</p>
          <p className="mt-1 truncate text-2xl font-semibold text-white tabular-nums">{value}</p>
        </div>
        <Icon size={20} className="mt-1 shrink-0 text-cyan-400" />
      </div>
      {progress != null && (
        <div className="mt-3 h-1.5 overflow-hidden rounded-full bg-slate-800">
          <div
            className={`h-full rounded-full transition-all ${
              safeProgress >= 90
                ? "bg-red-400"
                : safeProgress >= 70
                  ? "bg-amber-400"
                  : "bg-emerald-400"
            }`}
            style={{ width: `${safeProgress}%` }}
          />
        </div>
      )}
      <p className="mt-2 truncate text-xs text-slate-500" title={detail}>{detail}</p>
    </div>
  );
}

function AdapterRow({ adapter }: { adapter: DiagnosticsAdapterState }) {
  const totalReads = adapter.successfulReadCount + adapter.failedReadCount;
  const successRate = totalReads > 0 ? (adapter.successfulReadCount / totalReads) * 100 : 0;
  return (
    <tr className="border-b border-slate-800/50 last:border-0 hover:bg-slate-800/25">
      <td className="px-4 py-3">
        <div className="font-medium text-slate-200">{adapter.instanceName}</div>
        <div className="text-[11px] text-slate-500">{adapter.adapterType}</div>
      </td>
      <td className="px-4 py-3">
        <span className={`inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-medium ${toneForState(adapter.health, adapter.connected)}`}>
          <span className={`h-1.5 w-1.5 rounded-full ${adapter.connected ? "bg-emerald-400" : "bg-red-400"}`} />
          {adapter.health}
        </span>
      </td>
      <td className="px-4 py-3 text-right font-mono text-xs text-slate-300">
        {adapter.successfulReadCount.toLocaleString()}
      </td>
      <td className="px-4 py-3 text-right font-mono text-xs text-slate-300">
        {adapter.failedReadCount.toLocaleString()}
      </td>
      <td className="px-4 py-3 text-right text-xs text-slate-400">
        {totalReads > 0 ? `${successRate.toFixed(2)}%` : "—"}
      </td>
      <td className="px-4 py-3 text-right text-xs text-slate-500">
        {formatDate(adapter.lastSuccessfulReadUtc)}
      </td>
    </tr>
  );
}

export default function DiagnosticsPage() {
  const [snapshot, setSnapshot] = useState<DiagnosticsSnapshot | null>(null);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async (initial = false) => {
    if (initial) setLoading(true);
    else setRefreshing(true);
    try {
      setSnapshot(await getDiagnostics());
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Unable to load diagnostics");
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    void load(true);
    const interval = window.setInterval(() => void load(false), 5_000);
    return () => window.clearInterval(interval);
  }, [load]);

  if (loading && !snapshot) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center gap-3">
        <Loader2 size={32} className="animate-spin text-cyan-400" />
        <p className="text-sm text-slate-400">Sampling gateway diagnostics…</p>
      </div>
    );
  }

  if (error && !snapshot) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center text-center">
        <AlertTriangle size={42} className="mb-4 text-red-400" />
        <h2 className="text-lg font-semibold text-white">Diagnostics unavailable</h2>
        <p className="mt-2 max-w-xl text-sm text-slate-500">{error}</p>
        <button
          onClick={() => void load(true)}
          className="mt-6 inline-flex items-center gap-2 rounded-lg bg-cyan-700 px-4 py-2 text-sm font-medium text-white hover:bg-cyan-600"
        >
          <RefreshCw size={15} /> Retry
        </button>
      </div>
    );
  }

  if (!snapshot) return null;

  const queueUtilization = Number.isFinite(snapshot.queue.utilizationPercent)
    ? snapshot.queue.utilizationPercent
    : snapshot.queue.capacity > 0
      ? (snapshot.queue.depth / snapshot.queue.capacity) * 100
      : 0;
  const ha = snapshot.highAvailability;
  const replicationHealthy = ha.enabled && ha.ready && !ha.lastReplicationError;

  return (
    <div className="space-y-6">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <div className="flex items-center gap-2">
            <Activity size={22} className="text-cyan-400" />
            <h1 className="text-2xl font-bold tracking-tight text-white">System Diagnostics</h1>
          </div>
          <p className="mt-1 text-sm text-slate-500">Runtime, storage, connectivity, and HA health · 5-second polling</p>
        </div>
        <div className="flex items-center gap-3">
          <div className="flex items-center gap-2 text-xs text-slate-500">
            <span className="relative flex h-2 w-2">
              <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-emerald-400 opacity-50" />
              <span className="relative inline-flex h-2 w-2 rounded-full bg-emerald-400" />
            </span>
            Live · {formatDate(snapshot.collectedAtUtc)}
          </div>
          <button
            onClick={() => void load(false)}
            disabled={refreshing}
            className="inline-flex items-center gap-2 rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-300 hover:bg-slate-800 disabled:opacity-50"
          >
            <RefreshCw size={14} className={refreshing ? "animate-spin" : ""} /> Refresh
          </button>
        </div>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-xs text-amber-300">
          <AlertTriangle size={15} /> Polling failed; the last successful sample remains visible. {error}
        </div>
      )}

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <MetricCard
          label="Ingestion queue"
          value={`${snapshot.queue.depth.toLocaleString()} / ${snapshot.queue.capacity.toLocaleString()}`}
          detail={`${queueUtilization.toFixed(1)}% used · ${snapshot.queue.ingestionRatePerSecond.toFixed(1)} values/s`}
          icon={Layers3}
          progress={queueUtilization}
        />
        <MetricCard
          label="Database footprint"
          value={formatBytes(snapshot.database.totalFileBytes)}
          detail={`${snapshot.database.sensorDataRows.toLocaleString()} sensor rows`}
          icon={Database}
        />
        <MetricCard
          label="SignalR clients"
          value={snapshot.signalR.activeClients.toLocaleString()}
          detail={`${snapshot.activeAlarmCount.toLocaleString()} active alarms`}
          icon={Users}
        />
        <MetricCard
          label="Gateway uptime"
          value={snapshot.uptime || "—"}
          detail={`${snapshot.queue.totalProcessed.toLocaleString()} values processed`}
          icon={Clock3}
        />
      </section>

      <section>
        <div className="mb-3 flex items-center gap-2">
          <Cpu size={17} className="text-cyan-400" />
          <h2 className="font-semibold text-white">Process Resources</h2>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <MetricCard
            label="CPU"
            value={`${snapshot.process.cpuUsagePercent.toFixed(1)}%`}
            detail="Normalized across available cores"
            icon={Cpu}
            progress={snapshot.process.cpuUsagePercent}
          />
          <MetricCard
            label="Working set"
            value={formatBytes(snapshot.process.workingSetBytes)}
            detail="Physical process memory"
            icon={MemoryStick}
          />
          <MetricCard
            label="Managed heap"
            value={formatBytes(snapshot.process.managedMemoryBytes)}
            detail={`${snapshot.process.gen2Collections.toLocaleString()} Gen 2 collections`}
            icon={Server}
          />
          <MetricCard
            label="Threads"
            value={snapshot.process.threadCount.toLocaleString()}
            detail="Active process threads"
            icon={Network}
          />
        </div>
      </section>

      <section className="grid grid-cols-1 gap-6 2xl:grid-cols-2">
        <div className="rounded-2xl border border-slate-800/70 bg-slate-900/60 p-5">
          <div className="mb-5 flex items-center justify-between gap-3">
            <div className="flex items-center gap-2">
              <HardDrive size={18} className="text-violet-400" />
              <div>
                <h2 className="font-semibold text-white">SQLite Storage</h2>
                <p className="mt-0.5 max-w-md truncate text-xs text-slate-500" title={snapshot.database.path}>{snapshot.database.path}</p>
              </div>
            </div>
            <span className="rounded-full border border-violet-500/30 bg-violet-500/10 px-2 py-0.5 text-[11px] text-violet-300">WAL monitored</span>
          </div>
          <div className="grid grid-cols-2 gap-3">
            {[
              ["Main file", snapshot.database.mainFileBytes],
              ["WAL", snapshot.database.walFileBytes],
              ["Shared memory", snapshot.database.sharedMemoryFileBytes],
              ["Total", snapshot.database.totalFileBytes],
            ].map(([label, bytes]) => (
              <div key={String(label)} className="rounded-lg border border-slate-800 bg-slate-950/50 p-3">
                <p className="text-[11px] text-slate-500">{String(label)}</p>
                <p className="mt-1 font-mono text-lg text-slate-200">{formatBytes(Number(bytes))}</p>
              </div>
            ))}
          </div>
        </div>

        <div className="rounded-2xl border border-slate-800/70 bg-slate-900/60 p-5">
          <div className="mb-5 flex items-center justify-between gap-3">
            <div className="flex items-center gap-2">
              <ShieldCheck size={18} className="text-emerald-400" />
              <div>
                <h2 className="font-semibold text-white">High Availability</h2>
                <p className="mt-0.5 text-xs text-slate-500">Leader lease and WAL replication state</p>
              </div>
            </div>
            <span className={`rounded-full border px-2 py-0.5 text-[11px] ${toneForState(ha.enabled ? (ha.ready ? "Healthy" : "Degraded") : "Standalone", ha.enabled ? ha.ready : undefined)}`}>
              {ha.enabled ? (ha.ready ? "Ready" : "Not ready") : "Standalone"}
            </span>
          </div>
          <dl className="grid grid-cols-1 gap-x-6 gap-y-3 text-sm sm:grid-cols-2">
            <div><dt className="text-xs text-slate-500">Role</dt><dd className="mt-1 flex items-center gap-2 text-slate-200"><span className={`h-2 w-2 rounded-full ${ha.isLeader ? "bg-emerald-400" : "bg-sky-400"}`} />{ha.role}{ha.isLeader ? " · leader" : ""}</dd></div>
            <div><dt className="text-xs text-slate-500">Epoch</dt><dd className="mt-1 font-mono text-slate-200">{ha.epoch.toLocaleString()}</dd></div>
            <div><dt className="text-xs text-slate-500">Instance</dt><dd className="mt-1 truncate font-mono text-xs text-slate-300" title={ha.instanceId}>{ha.instanceId || "—"}</dd></div>
            <div><dt className="text-xs text-slate-500">Leader</dt><dd className="mt-1 truncate font-mono text-xs text-slate-300" title={ha.leaderInstanceId ?? ""}>{ha.leaderInstanceId ?? "—"}</dd></div>
            <div><dt className="text-xs text-slate-500">Lease expires</dt><dd className="mt-1 text-slate-300">{formatDate(ha.leaseExpiresAtUtc)}</dd></div>
            <div><dt className="text-xs text-slate-500">Last heartbeat</dt><dd className="mt-1 text-slate-300">{formatDate(ha.lastHeartbeatAtUtc)}</dd></div>
            <div><dt className="text-xs text-slate-500">Last role change</dt><dd className="mt-1 text-slate-300">{formatDate(ha.lastRoleChangeAtUtc)}</dd></div>
            <div><dt className="text-xs text-slate-500">Last replication</dt><dd className="mt-1 text-slate-300">{formatDate(ha.lastReplicationAtUtc)}</dd></div>
          </dl>
          <div className={`mt-4 flex items-start gap-2 rounded-lg border px-3 py-2 text-xs ${replicationHealthy ? "border-emerald-500/20 bg-emerald-500/5 text-emerald-300" : ha.lastReplicationError ? "border-red-500/30 bg-red-500/10 text-red-300" : "border-slate-700 bg-slate-800/50 text-slate-400"}`}>
            {replicationHealthy ? <CheckCircle2 size={15} className="shrink-0" /> : ha.lastReplicationError ? <XCircle size={15} className="shrink-0" /> : <Network size={15} className="shrink-0" />}
            <span>{ha.lastReplicationError ?? (ha.enabled ? `${formatBytes(ha.lastReplicatedBytes)} replicated in the latest cycle` : "Replication is disabled in standalone mode")}</span>
          </div>
        </div>
      </section>

      <section className="overflow-hidden rounded-2xl border border-slate-800/70 bg-slate-900/60">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4">
          <div className="flex items-center gap-2">
            <Cable size={18} className="text-sky-400" />
            <div>
              <h2 className="font-semibold text-white">Protocol Adapters</h2>
              <p className="mt-0.5 text-xs text-slate-500">Live connectivity and read reliability</p>
            </div>
          </div>
          <span className="text-xs text-slate-500">{snapshot.adapters.length} configured</span>
        </div>
        {snapshot.adapters.length === 0 ? (
          <div className="flex flex-col items-center justify-center py-12 text-center">
            <Cable size={34} className="mb-3 text-slate-600" />
            <p className="text-sm text-slate-400">No adapters are configured</p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[760px] text-left text-sm">
              <thead className="border-b border-slate-800 bg-slate-950/40 text-[11px] uppercase tracking-wider text-slate-500">
                <tr>
                  <th className="px-4 py-3 font-medium">Adapter</th>
                  <th className="px-4 py-3 font-medium">State</th>
                  <th className="px-4 py-3 text-right font-medium">Successful</th>
                  <th className="px-4 py-3 text-right font-medium">Failed</th>
                  <th className="px-4 py-3 text-right font-medium">Success rate</th>
                  <th className="px-4 py-3 text-right font-medium">Last read</th>
                </tr>
              </thead>
              <tbody>{snapshot.adapters.map((adapter) => <AdapterRow key={adapter.instanceName} adapter={adapter} />)}</tbody>
            </table>
          </div>
        )}
      </section>

      <div className="flex items-center justify-end gap-2 text-[11px] text-slate-600">
        <Bell size={12} /> {snapshot.activeAlarmCount} active alarm{snapshot.activeAlarmCount === 1 ? "" : "s"} · polling active
      </div>
    </div>
  );
}
