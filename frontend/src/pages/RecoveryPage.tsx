import { useCallback, useEffect, useState } from "react";
import { AlertTriangle, CheckCircle2, DatabaseBackup, Play, RefreshCw, RotateCcw, ShieldCheck } from "lucide-react";
import { createBackup, getBackups } from "@/api/client";
import type { BackupInfo } from "@/api/types";
import {
  executeRecovery,
  getRecoveryStatus,
  preflightRecovery,
  stageLastRollback,
  stageRecovery,
  type RecoveryPlan,
  type RecoveryPreflightReport,
  type RecoveryStatus,
} from "@/api/recovery";

// R1 extended the backend BackupInfo contract with integrity/release metadata.
// Keep the page compatible with the older shared frontend contract until the API
// types are regenerated/consolidated; all added fields are optional at this boundary.
type VerifiedBackupInfo = BackupInfo & {
  verified?: boolean;
  sha256?: string | null;
  integrityError?: string | null;
  productMajor?: number | null;
  productMinor?: number | null;
  schemaVersion?: number | null;
};

function formatBytes(bytes: number | null): string {
  if (bytes == null || !Number.isFinite(bytes)) return "—";
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) { value /= 1024; index += 1; }
  return `${value.toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

export default function RecoveryPage() {
  const [backups, setBackups] = useState<VerifiedBackupInfo[]>([]);
  const [status, setStatus] = useState<RecoveryStatus | null>(null);
  const [selectedFile, setSelectedFile] = useState("");
  const [preflight, setPreflight] = useState<RecoveryPreflightReport | null>(null);
  const [plan, setPlan] = useState<RecoveryPlan | null>(null);
  const [reason, setReason] = useState("");
  const [confirmation, setConfirmation] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const refresh = useCallback(async () => {
    try {
      setError("");
      const [nextBackups, nextStatus] = await Promise.all([getBackups(), getRecoveryStatus()]);
      setBackups(nextBackups);
      setStatus(nextStatus);
      if (nextStatus.plan) setPlan(nextStatus.plan);
    } catch (err) {
      setError(errorText(err));
    }
  }, []);

  useEffect(() => { void refresh(); }, [refresh]);

  async function createFreshBackup() {
    try {
      setBusy(true);
      setError("");
      const created = await createBackup();
      setNotice(`Verified backup ${created.fileName} created.`);
      await refresh();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function runPreflight() {
    if (!selectedFile) return;
    try {
      setBusy(true);
      setError("");
      setNotice("");
      const result = await preflightRecovery(selectedFile);
      setPreflight(result);
      setPlan(null);
      setConfirmation("");
      if (!result.accepted) setError(result.error ?? "Recovery preflight rejected this backup.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function stage() {
    if (!selectedFile || !preflight?.accepted) return;
    try {
      setBusy(true);
      setError("");
      const staged = await stageRecovery(selectedFile, reason);
      setPlan(staged);
      setStatus(await getRecoveryStatus());
      setConfirmation("");
      setNotice("Recovery plan staged. The running database has not been modified.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function execute() {
    if (!plan || confirmation !== "RESTORE") return;
    try {
      setBusy(true);
      setError("");
      const response = await executeRecovery(plan.planId);
      setNotice(response.message);
      setConfirmation("");
      // The host will terminate only after the response is flushed. Do not poll in
      // this code path; the process supervisor owns restart and startup restore.
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function stageRollback() {
    try {
      setBusy(true);
      setError("");
      const staged = await stageLastRollback(reason || "Rollback the last completed restore.");
      setPlan(staged);
      setSelectedFile(staged.backupFile);
      setPreflight(await preflightRecovery(staged.backupFile));
      setStatus(await getRecoveryStatus());
      setConfirmation("");
      setNotice("Verified rollback artifact staged as a new recovery plan. Review it before execute.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 lg:flex-row lg:items-end lg:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-amber-400">
            <ShieldCheck size={15} /> Restart-bound recovery
          </div>
          <h1 className="text-2xl font-semibold text-white">Recovery Orchestrator</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Restore only through verified preflight, immutable SHA-256 staging and explicit execution. Database replacement happens during restart before SQLite opens.
          </p>
        </div>
        <div className="flex gap-2">
          <button type="button" onClick={() => void refresh()} className="flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800"><RefreshCw size={15} /> Refresh</button>
          <button disabled={busy} type="button" onClick={() => void createFreshBackup()} className="flex items-center gap-2 rounded bg-industrial-600 px-3 py-2 text-sm text-white disabled:opacity-50"><DatabaseBackup size={15} /> Create backup</button>
        </div>
      </header>

      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-900/60 bg-emerald-950/20 px-4 py-3 text-sm text-emerald-300">{notice}</div>}

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <div className="grid gap-3 md:grid-cols-3">
          <StatusCard label="Recovery phase" value={status?.phase ?? "Unknown"} detail={status?.detail ?? "Status not loaded."} />
          <StatusCard label="Last restored backup" value={status?.lastRestoreResult?.restoredBackup ?? "—"} detail={status?.lastRestoreResult?.restoredAtUtc ? new Date(status.lastRestoreResult.restoredAtUtc).toLocaleString() : "No completed restore recorded."} />
          <StatusCard label="Rollback artifact" value={status?.rollbackAvailable ? status.rollbackBackup ?? "Available" : "Not available"} detail="Rollback is staged as a new plan; it is never executed immediately." />
        </div>
        {status?.rollbackAvailable && <div className="mt-3 flex justify-end"><button disabled={busy} type="button" onClick={() => void stageRollback()} className="flex items-center gap-2 rounded border border-amber-700 bg-amber-950/20 px-3 py-2 text-sm text-amber-200 disabled:opacity-50"><RotateCcw size={15} /> Stage last rollback</button></div>}
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <h2 className="text-sm font-semibold text-white">1. Select verified backup</h2>
        <p className="mt-1 text-xs text-gray-500">Only backups with matching integrity metadata can pass preflight.</p>
        <div className="mt-3 grid gap-2 lg:grid-cols-2">
          {backups.length === 0 && <div className="rounded border border-dashed border-gray-800 p-4 text-xs text-gray-500">No backups available.</div>}
          {backups.map((backup) => <button key={backup.fileName} type="button" onClick={() => { setSelectedFile(backup.fileName); setPreflight(null); setPlan(null); setConfirmation(""); }} className={`rounded border p-3 text-left ${selectedFile === backup.fileName ? "border-industrial-600 bg-industrial-950/30" : "border-gray-800 bg-gray-950/40 hover:border-gray-700"}`}>
            <div className="flex items-center justify-between gap-3"><span className="truncate font-mono text-xs text-gray-200">{backup.fileName}</span><span className={`rounded border px-2 py-0.5 text-[10px] ${backup.verified === true ? "border-emerald-800 text-emerald-300" : "border-red-800 text-red-300"}`}>{backup.verified === true ? "VERIFIED" : "INVALID"}</span></div>
            <div className="mt-2 text-[10px] text-gray-500">{formatBytes(backup.sizeBytes)} · {new Date(backup.createdAt).toLocaleString()} · release {backup.productMajor ?? "?"}.{backup.productMinor ?? "?"}/schema {backup.schemaVersion ?? "?"}</div>
          </button>)}
        </div>
        <div className="mt-3 flex justify-end"><button disabled={busy || !selectedFile} type="button" onClick={() => void runPreflight()} className="rounded border border-sky-700 bg-sky-950/20 px-3 py-2 text-sm text-sky-200 disabled:opacity-40">Run preflight</button></div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <h2 className="text-sm font-semibold text-white">2. Review and stage</h2>
        {!preflight && <div className="mt-3 rounded border border-dashed border-gray-800 p-4 text-xs text-gray-500">Run preflight on a backup first.</div>}
        {preflight && <div className="mt-3 space-y-3">
          <div className={`rounded border p-3 text-sm ${preflight.accepted ? "border-emerald-900/60 bg-emerald-950/20 text-emerald-200" : "border-red-900/60 bg-red-950/20 text-red-300"}`}>
            <div className="flex items-center gap-2">{preflight.accepted ? <CheckCircle2 size={16} /> : <AlertTriangle size={16} />}<b>{preflight.accepted ? "Preflight accepted" : "Preflight rejected"}</b></div>
            <div className="mt-2 grid gap-1 font-mono text-[11px] opacity-90"><span>backup: {preflight.backupFile}</span><span>sha256: {preflight.sha256 ?? "—"}</span><span>size: {formatBytes(preflight.sizeBytes)}</span><span>compatibility: {preflight.compatibility}</span></div>
            {preflight.error && <div className="mt-2 text-xs">{preflight.error}</div>}
          </div>
          <label className="block text-xs text-gray-500">Recovery reason
            <textarea className="input mt-1 min-h-[72px] w-full resize-y" maxLength={500} value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Why is this restore required? Ticket/change reference, observed failure, intended recovery point…" />
          </label>
          <div className="flex justify-end"><button disabled={busy || !preflight.accepted} type="button" onClick={() => void stage()} className="rounded bg-industrial-600 px-4 py-2 text-sm text-white disabled:opacity-40">Stage immutable plan</button></div>
        </div>}
      </section>

      <section className="rounded-lg border border-red-900/40 bg-red-950/10 p-4">
        <h2 className="text-sm font-semibold text-white">3. Execute staged plan</h2>
        <p className="mt-1 text-xs text-gray-500">Execute revalidates the backup against the staged SHA-256. A mismatch blocks recovery. A valid plan queues restart-bound restore and the current database is backed up before replacement.</p>
        {!plan && <div className="mt-3 rounded border border-dashed border-gray-800 p-4 text-xs text-gray-500">No plan is staged.</div>}
        {plan && <div className="mt-3 space-y-3">
          <div className="rounded border border-gray-800 bg-gray-950/50 p-3 font-mono text-xs text-gray-400"><div>plan: {plan.planId}</div><div>backup: {plan.backupFile}</div><div>sha256: {plan.sha256}</div><div>actor: {plan.actor}</div><div>source: {plan.source}</div><div>state: {plan.state}</div></div>
          <label className="block text-xs text-gray-500">Type <span className="font-mono text-red-300">RESTORE</span> to enable execute
            <input className="input mt-1 w-full max-w-xs font-mono" value={confirmation} onChange={(event) => setConfirmation(event.target.value)} disabled={plan.state !== "Staged"} />
          </label>
          <div className="flex justify-end"><button disabled={busy || plan.state !== "Staged" || confirmation !== "RESTORE"} type="button" onClick={() => void execute()} className="flex items-center gap-2 rounded bg-red-700 px-4 py-2 text-sm font-medium text-white hover:bg-red-600 disabled:cursor-not-allowed disabled:opacity-40"><Play size={15} /> Execute & restart</button></div>
        </div>}
      </section>

      <div className="rounded border border-amber-800/50 bg-amber-950/20 p-3 text-sm text-amber-200">
        Recovery changes application data, not PLC/SIS logic. Still coordinate restore timing with plant operations: historian, alarms, work orders and configuration may roll back to the selected recovery point.
      </div>
    </div>
  );
}

function StatusCard({ label, value, detail }: { label: string; value: string; detail: string }) {
  return <div className="rounded border border-gray-800 bg-gray-950/50 p-3"><div className="text-[10px] uppercase tracking-wide text-gray-600">{label}</div><div className="mt-1 truncate text-sm font-medium text-gray-200" title={value}>{value}</div><div className="mt-1 text-[10px] leading-4 text-gray-500">{detail}</div></div>;
}
