import { useCallback, useEffect, useState } from "react";
import { AlertTriangle, CheckCircle2, History, RefreshCw, ShieldCheck } from "lucide-react";
import { getRecoveryAuditHistory, type RecoveryAuditHistory } from "@/api/recovery";

function shortHash(value: string | null): string {
  if (!value) return "—";
  return value.length > 18 ? `${value.slice(0, 10)}…${value.slice(-6)}` : value;
}

export default function RecoveryAuditPage() {
  const [history, setHistory] = useState<RecoveryAuditHistory | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    try {
      setLoading(true);
      setError("");
      setHistory(await getRecoveryAuditHistory(200));
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-cyan-400">
            <History size={15} /> Recovery evidence
          </div>
          <h1 className="text-2xl font-semibold text-white">Recovery Audit Ledger</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Append-only local recovery evidence chained with SHA-256. Export critical evidence to your external SIEM/WORM platform for long-term retention.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void load()}
          disabled={loading}
          className="inline-flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800 disabled:opacity-50"
        >
          <RefreshCw size={15} className={loading ? "animate-spin" : ""} /> Refresh
        </button>
      </header>

      {error && (
        <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>
      )}

      <section className={`rounded-lg border p-4 ${history?.integrityValid === false ? "border-red-800 bg-red-950/20" : "border-emerald-900/60 bg-emerald-950/10"}`}>
        <div className="flex items-start gap-3">
          {history?.integrityValid === false
            ? <AlertTriangle size={20} className="mt-0.5 shrink-0 text-red-300" />
            : <ShieldCheck size={20} className="mt-0.5 shrink-0 text-emerald-300" />}
          <div>
            <div className="font-medium text-white">
              {history?.integrityValid === false ? "Audit chain integrity failure" : "Audit chain verified"}
            </div>
            <div className="mt-1 text-xs text-gray-400">
              {history?.integrityValid === false
                ? history.integrityError
                : `${history?.totalEntries ?? 0} chained recovery events validated.`}
            </div>
          </div>
        </div>
      </section>

      <section className="overflow-hidden rounded-lg border border-gray-800 bg-gray-900/60">
        <div className="border-b border-gray-800 px-4 py-3 text-sm font-semibold text-white">Latest recovery events</div>
        <div className="overflow-x-auto">
          <table className="min-w-full text-left text-xs">
            <thead className="bg-gray-950/60 text-[10px] uppercase tracking-wide text-gray-500">
              <tr>
                <th className="px-4 py-2">Time</th>
                <th className="px-4 py-2">Actor</th>
                <th className="px-4 py-2">Action</th>
                <th className="px-4 py-2">Outcome</th>
                <th className="px-4 py-2">Backup / Plan</th>
                <th className="px-4 py-2">Evidence</th>
              </tr>
            </thead>
            <tbody>
              {!history || history.entries.length === 0 ? (
                <tr><td colSpan={6} className="px-4 py-10 text-center text-gray-500">No recovery audit events recorded yet.</td></tr>
              ) : history.entries.map((entry) => (
                <tr key={entry.eventId} className="border-t border-gray-800/70 align-top text-gray-300">
                  <td className="whitespace-nowrap px-4 py-3 text-gray-500">{new Date(entry.atUtc).toLocaleString()}</td>
                  <td className="px-4 py-3 font-medium text-gray-200">{entry.actor}</td>
                  <td className="px-4 py-3">{entry.action}</td>
                  <td className="px-4 py-3">
                    <span className={`inline-flex items-center gap-1 rounded border px-2 py-0.5 text-[10px] ${entry.outcome === "Rejected" ? "border-red-800 text-red-300" : "border-emerald-800/70 text-emerald-300"}`}>
                      {entry.outcome === "Rejected" ? <AlertTriangle size={11} /> : <CheckCircle2 size={11} />}
                      {entry.outcome}
                    </span>
                  </td>
                  <td className="max-w-xs px-4 py-3">
                    <div className="truncate font-mono text-[11px] text-gray-300" title={entry.backupFile ?? undefined}>{entry.backupFile ?? "—"}</div>
                    <div className="mt-1 font-mono text-[10px] text-gray-600" title={entry.planId ?? undefined}>{entry.planId ? `plan ${shortHash(entry.planId)}` : "no plan"}</div>
                  </td>
                  <td className="max-w-md px-4 py-3">
                    <div className="font-mono text-[10px] text-cyan-300" title={entry.sha256 ?? undefined}>sha {shortHash(entry.sha256)}</div>
                    {entry.reason && <div className="mt-1 text-gray-400" title={entry.reason}>{entry.reason}</div>}
                    {entry.detail && <div className="mt-1 text-[10px] leading-4 text-gray-600" title={entry.detail}>{entry.detail}</div>}
                    <div className="mt-1 font-mono text-[9px] text-gray-700" title={entry.entryHash}>chain {shortHash(entry.entryHash)}</div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
