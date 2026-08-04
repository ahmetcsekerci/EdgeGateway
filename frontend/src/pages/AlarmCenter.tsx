// =====================================================
// EdgeGateway — Alarm Center (Executive View)
// Live alarm monitoring with severity filtering
// =====================================================

import { useEffect, useState, useCallback } from "react";
import {
  AlertTriangle,
  Bell,
  BellOff,
  Filter,
  Search,
  Clock,
  CheckCircle2,
  Loader2,
  RefreshCw,
} from "lucide-react";
import {
  getAlarmSummary,
  getAlarmHistory,
  acknowledgeAlarms,
} from "@/api/client";
import type { AlarmSummary, AlarmInstance } from "@/api/types";
import { severityLabel } from "@/api/types";
import { useEdgeSignalR } from "@/hooks/useEdgeSignalR";

type SeverityFilter = "All" | "Critical" | "Warning" | "Info";

const severityBadge: Record<string, string> = {
  Critical: "bg-red-500/10 text-red-400",
  Warning: "bg-amber-500/10 text-amber-400",
  Info: "bg-blue-500/10 text-blue-400",
};

export default function AlarmCenter() {
  const [summary, setSummary] = useState<AlarmSummary | null>(null);
  const [alarms, setAlarms] = useState<AlarmInstance[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [severityFilter, setSeverityFilter] = useState<SeverityFilter>("All");
  const [search, setSearch] = useState("");

  const { connected, lastReceived } = useEdgeSignalR();

  const fetchData = useCallback(async () => {
    try {
      const [summaryRes, historyRes] = await Promise.all([
        getAlarmSummary(),
        getAlarmHistory(100),
      ]);
      setSummary(summaryRes);
      setAlarms(historyRes);
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Failed to load alarms");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    fetchData();
    const interval = setInterval(fetchData, 15_000);
    return () => clearInterval(interval);
  }, [fetchData]);

  // Refresh on new SignalR data
  useEffect(() => {
    if (lastReceived) {
      fetchData();
    }
  }, [lastReceived, fetchData]);

  const handleAcknowledge = async (alarmId: number) => {
    try {
      await acknowledgeAlarms([alarmId]);
      // Iyimser guncelleme — sunucu durumu bir sonraki yoklamada dogrulanir.
      setAlarms((prev) =>
        prev.map((a) =>
          a.id === alarmId
            ? {
                ...a,
                state: "Acknowledged",
                acknowledgedAt: new Date().toISOString(),
              }
            : a,
        ),
      );
    } catch (err) {
      console.error("Failed to acknowledge alarm:", err);
      setError(
        err instanceof Error ? err.message : "Failed to acknowledge alarm",
      );
    }
  };

  /** Alarm onaylandi mi? Backend state alanini kullanir. */
  const isAcknowledged = (a: AlarmInstance) =>
    a.state === "Acknowledged" || a.acknowledgedAt != null;

  // Filter and search
  const filteredAlarms = alarms.filter((alarm) => {
    const matchesSeverity =
      severityFilter === "All" ||
      severityLabel(alarm.severity) === severityFilter;
    const matchesSearch =
      search === "" ||
      alarm.tagId.toLowerCase().includes(search.toLowerCase()) ||
      alarm.ruleName.toLowerCase().includes(search.toLowerCase());
    return matchesSeverity && matchesSearch;
  });

  if (loading && !summary) {
    return (
      <div className="flex items-center justify-center py-24">
        <Loader2 size={32} className="animate-spin text-emerald-400" />
      </div>
    );
  }

  if (error && !summary) {
    return (
      <div className="flex flex-col items-center justify-center py-24 text-center">
        <AlertTriangle size={40} className="text-red-400 mb-4" />
        <p className="text-slate-300 text-lg">Unable to load alarms</p>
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
            Alarm Center
          </h1>
          <p className="mt-1 text-sm text-slate-400">
            Real-time alarm monitoring & acknowledgment
          </p>
        </div>
        <button
          onClick={fetchData}
          className="flex items-center gap-2 rounded-lg bg-slate-800/60 px-3 py-2 text-sm text-slate-300 hover:bg-slate-800 transition-colors"
        >
          <RefreshCw size={14} />
          Refresh
        </button>
      </div>

      {/* Summary cards */}
      {summary && (
        <div className="grid grid-cols-2 gap-4 sm:grid-cols-4">
          <div className="rounded-xl border border-red-500/30 bg-red-500/5 p-4 backdrop-blur-sm">
            <div className="flex items-center gap-2">
              <Bell size={16} className="text-red-400" />
              <span className="text-xs text-slate-400">Active</span>
            </div>
            <p className="mt-2 text-2xl font-bold text-white">
              {summary.criticalActive + summary.warningActive + summary.infoActive}
            </p>
          </div>
          <div className="rounded-xl border border-red-500/20 bg-slate-900/60 p-4 backdrop-blur-sm">
            <div className="flex items-center gap-2">
              <AlertTriangle size={16} className="text-red-400" />
              <span className="text-xs text-slate-400">Critical</span>
            </div>
            <p className="mt-2 text-2xl font-bold text-white">
              {summary.criticalActive}
            </p>
          </div>
          <div className="rounded-xl border border-amber-500/20 bg-slate-900/60 p-4 backdrop-blur-sm">
            <div className="flex items-center gap-2">
              <AlertTriangle size={16} className="text-amber-400" />
              <span className="text-xs text-slate-400">Warning</span>
            </div>
            <p className="mt-2 text-2xl font-bold text-white">
              {summary.warningActive}
            </p>
          </div>
          <div className="rounded-xl border border-blue-500/20 bg-slate-900/60 p-4 backdrop-blur-sm">
            <div className="flex items-center gap-2">
              <Bell size={16} className="text-blue-400" />
              <span className="text-xs text-slate-400">Info</span>
            </div>
            <p className="mt-2 text-2xl font-bold text-white">{summary.infoActive}</p>
          </div>
        </div>
      )}

      {/* Filters */}
      <div className="flex flex-col gap-3 sm:flex-row sm:items-center">
        <div className="flex items-center gap-2">
          <Filter size={14} className="text-slate-400" />
          <div className="flex gap-1">
            {(["All", "Critical", "Warning", "Info"] as SeverityFilter[]).map(
              (s) => (
                <button
                  key={s}
                  onClick={() => setSeverityFilter(s)}
                  className={`rounded-full px-3 py-1 text-xs font-medium transition-colors ${
                    severityFilter === s
                      ? "bg-emerald-500/20 text-emerald-400 border border-emerald-500/30"
                      : "bg-slate-800 text-slate-400 hover:text-slate-200"
                  }`}
                >
                  {s}
                </button>
              ),
            )}
          </div>
        </div>

        <div className="relative flex-1 sm:max-w-xs">
          <Search
            size={14}
            className="absolute left-3 top-1/2 -translate-y-1/2 text-slate-500"
          />
          <input
            type="text"
            placeholder="Search tags or messages..."
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            className="w-full rounded-lg bg-slate-800/60 border border-slate-700/50 pl-9 pr-3 py-2 text-sm text-slate-200 placeholder:text-slate-500 focus:outline-none focus:border-emerald-500/50 transition-colors"
          />
        </div>

        <div className="flex items-center gap-2 text-xs">
          <span
            className={`h-2 w-2 rounded-full ${connected ? "bg-emerald-400" : "bg-red-400"}`}
          />
          <span className="text-slate-500">
            {connected ? "Live updates" : "Offline"}
          </span>
        </div>
      </div>

      {/* Alarm list */}
      <div className="rounded-2xl border border-slate-800/60 bg-slate-900/60 backdrop-blur-sm overflow-hidden">
        {filteredAlarms.length === 0 ? (
          <div className="flex flex-col items-center justify-center py-16 text-center">
            <BellOff size={40} className="text-slate-600 mb-4" />
            <p className="text-slate-400 text-lg">No alarms found</p>
            <p className="text-slate-600 text-sm mt-1">
              {severityFilter !== "All" || search
                ? "Try adjusting your filters"
                : "All systems operational"}
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="border-b border-slate-800 text-left text-slate-400">
                  <th className="py-3 px-4 font-medium w-4">Status</th>
                  <th className="py-3 px-4 font-medium">Severity</th>
                  <th className="py-3 px-4 font-medium">Tag</th>
                  <th className="py-3 px-4 font-medium">Value</th>
                  <th className="py-3 px-4 font-medium">Rule</th>
                  <th className="py-3 px-4 font-medium">Occurred</th>
                  <th className="py-3 px-4 font-medium">Action</th>
                </tr>
              </thead>
              <tbody>
                {filteredAlarms.map((alarm) => (
                  <tr
                    key={alarm.id}
                    className={`border-b border-slate-800/30 last:border-0 transition-colors hover:bg-slate-800/30 ${
                      !isAcknowledged(alarm) &&
                      severityLabel(alarm.severity) === "Critical"
                        ? "bg-red-500/5"
                        : ""
                    }`}
                  >
                    <td className="py-3 px-4">
                      {isAcknowledged(alarm) ? (
                        <CheckCircle2 size={16} className="text-emerald-400" />
                      ) : (
                        <span className="relative flex h-2 w-2">
                          <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-red-400 opacity-75" />
                          <span className="relative inline-flex h-2 w-2 rounded-full bg-red-500" />
                        </span>
                      )}
                    </td>

                    <td className="py-3 px-4">
                      <span
                        className={`inline-flex rounded-full px-2 py-0.5 text-[10px] font-semibold ${severityBadge[severityLabel(alarm.severity)]}`}
                      >
                        {severityLabel(alarm.severity)}
                      </span>
                    </td>

                    <td className="py-3 px-4 font-medium text-white">
                      {alarm.tagId}
                    </td>

                    <td className="py-3 px-4 text-slate-300 font-mono text-xs">
                      {alarm.triggerValue.toFixed(2)}
                    </td>

                    <td className="py-3 px-4 text-slate-400 max-w-xs truncate">
                      {alarm.ruleName}
                    </td>

                    <td className="py-3 px-4 text-slate-500 whitespace-nowrap">
                      <div className="flex items-center gap-1">
                        <Clock size={12} />
                        {new Date(alarm.occurredAt).toLocaleTimeString()}
                      </div>
                    </td>

                    <td className="py-3 px-4">
                      {!isAcknowledged(alarm) ? (
                        <button
                          onClick={() => handleAcknowledge(alarm.id)}
                          className="rounded-lg bg-emerald-600/20 px-3 py-1 text-xs font-medium text-emerald-400 hover:bg-emerald-600/30 transition-colors"
                        >
                          Ack
                        </button>
                      ) : (
                        <span className="text-xs text-slate-600">
                          Acknowledged
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
