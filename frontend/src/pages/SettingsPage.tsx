import { useState, useCallback, useEffect } from "react";
import {
  getBackups,
  createBackup,
  getRuntimeConfig,
  updateRetentionSettings,
} from "@/api/client";
import type { BackupInfo, BackupResult, RetentionConfig } from "@/api/types";
import {
  Download,
  HardDrive,
  RefreshCw,
  Clock,
  AlertTriangle,
  CheckCircle2,
  Loader2,
  Database,
  ShieldCheck,
} from "lucide-react";
import SmtpSettingsCard from "@/components/SmtpSettingsCard";
import ApprovalSettingsCard from "@/components/ApprovalSettingsCard";
import DemoModeSettingsCard from "@/components/DemoModeSettingsCard";
import UserManagement from "./UserManagement";
import { useAuth } from "@/auth/AuthContext";
import { Link } from "react-router-dom";

// Backup listing gained integrity metadata in the hardened recovery work. The shared
// frontend BackupInfo contract is intentionally kept backward-compatible here until
// API types are consolidated/generated from the server contract.
type VerifiedBackupInfo = BackupInfo & {
  verified?: boolean;
  sha256?: string | null;
  integrityError?: string | null;
  productMajor?: number | null;
  productMinor?: number | null;
  schemaVersion?: number | null;
};

function formatBytes(bytes: number): string {
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB"];
  const i = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  return `${(bytes / Math.pow(1024, i)).toFixed(2)} ${units[i]}`;
}

function formatDate(iso: string): string {
  const d = new Date(iso);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export default function SettingsPage() {
  const { hasRole } = useAuth();
  const [tab, setTab] = useState<"general" | "users">("general");

  const [backups, setBackups] = useState<VerifiedBackupInfo[]>([]);
  const [loadingBackups, setLoadingBackups] = useState(false);
  const [backupError, setBackupError] = useState<string | null>(null);
  const [creatingBackup, setCreatingBackup] = useState(false);
  const [actionFeedback, setActionFeedback] = useState<string | null>(null);

  const [retentionDays, setRetentionDays] = useState<number | null>(null);
  const [diskPath, setDiskPath] = useState("");
  const [retentionError, setRetentionError] = useState<string | null>(null);
  const [loadingRetention, setLoadingRetention] = useState(true);
  const [savingRetention, setSavingRetention] = useState(false);

  const showFeedback = (msg: string) => {
    setActionFeedback(msg);
    window.setTimeout(() => setActionFeedback(null), 4000);
  };

  const fetchBackups = useCallback(async () => {
    setLoadingBackups(true);
    setBackupError(null);
    try {
      setBackups(await getBackups());
    } catch (err: unknown) {
      setBackupError(err instanceof Error ? err.message : "Could not load backups");
    } finally {
      setLoadingBackups(false);
    }
  }, []);

  const fetchRetention = useCallback(async () => {
    setLoadingRetention(true);
    setRetentionError(null);
    try {
      const config = await getRuntimeConfig();
      setRetentionDays(config.purgeMaxAgeDays);
      setDiskPath(config.purgeDiskPath);
    } catch (err: unknown) {
      setRetentionDays(null);
      setDiskPath("");
      setRetentionError(
        err instanceof Error ? err.message : "Could not load the effective retention policy",
      );
    } finally {
      setLoadingRetention(false);
    }
  }, []);

  useEffect(() => {
    void fetchBackups();
    void fetchRetention();
  }, [fetchBackups, fetchRetention]);

  const handleCreateBackup = async () => {
    setCreatingBackup(true);
    setActionFeedback(null);
    try {
      const result: BackupResult = await createBackup();
      showFeedback(`Backup created: ${result.fileName} (${formatBytes(result.sizeBytes)})`);
      await fetchBackups();
    } catch (err: unknown) {
      setBackupError(err instanceof Error ? err.message : "Backup creation failed");
    } finally {
      setCreatingBackup(false);
    }
  };

  const handleSaveRetention = async () => {
    if (
      retentionDays === null ||
      !Number.isFinite(retentionDays) ||
      retentionDays < 1 ||
      retentionDays > 3650 ||
      !diskPath.trim()
    ) {
      setRetentionError(
        "Load a valid effective policy before saving (1–3650 days and a storage path are required).",
      );
      return;
    }

    setSavingRetention(true);
    setRetentionError(null);
    try {
      const config: RetentionConfig = { retentionDays, diskPath: diskPath.trim() };
      const saved = await updateRetentionSettings(config);
      setRetentionDays(saved.retentionDays);
      setDiskPath(saved.diskPath);
      showFeedback("Retention settings saved.");
    } catch (err: unknown) {
      setRetentionError(err instanceof Error ? err.message : "Failed to save retention");
    } finally {
      setSavingRetention(false);
    }
  };

  const canSaveRetention =
    !loadingRetention &&
    !savingRetention &&
    retentionDays !== null &&
    Number.isFinite(retentionDays) &&
    retentionDays >= 1 &&
    retentionDays <= 3650 &&
    diskPath.trim().length > 0;

  return (
    <div className="space-y-6 max-w-4xl">
      <div>
        <h1 className="text-2xl font-bold tracking-tight text-gray-100">Settings</h1>
        <p className="text-sm text-gray-400 mt-1">
          Gateway configuration, verified database backups, and retention policies.
        </p>
      </div>

      <div className="flex gap-1 border-b border-gray-800">
        <TabBtn active={tab === "general"} onClick={() => setTab("general")}>General</TabBtn>
        {hasRole("admin") && (
          <TabBtn active={tab === "users"} onClick={() => setTab("users")}>Users</TabBtn>
        )}
      </div>

      {tab === "users" && hasRole("admin") && (
        <div className="space-y-4">
          <div className="flex justify-end">
            <Link to="/app/system/users/org-chart" className="text-sm text-industrial-400 hover:text-industrial-300">
              View user organization hierarchy
            </Link>
          </div>
          <UserManagement />
        </div>
      )}

      {tab === "general" && (
        <>
          {actionFeedback && (
            <div className="flex items-center gap-2 px-4 py-2 rounded-md bg-industrial-500/10 border border-industrial-500/20 text-sm text-industrial-400">
              <CheckCircle2 size={16} /> {actionFeedback}
            </div>
          )}

          <DemoModeSettingsCard />

          <div className="rounded-lg border border-gray-800 bg-gray-950/60 backdrop-blur">
            <div className="flex flex-col gap-3 px-5 py-4 border-b border-gray-800 sm:flex-row sm:items-center sm:justify-between">
              <div className="flex items-center gap-3">
                <HardDrive className="h-5 w-5 text-industrial-500" />
                <div>
                  <h2 className="text-base font-semibold text-gray-100">Verified Database Backups</h2>
                  <p className="mt-0.5 text-xs text-gray-500">Backup creation is non-destructive. Restore is handled separately by the Recovery Orchestrator.</p>
                </div>
              </div>
              <div className="flex flex-wrap gap-2">
                {hasRole("admin") && (
                  <Link
                    to="/app/system/recovery"
                    className="inline-flex items-center gap-2 rounded-md border border-amber-700/70 bg-amber-950/20 px-3 py-1.5 text-sm font-medium text-amber-200 hover:bg-amber-950/40"
                  >
                    <ShieldCheck size={14} /> Open Recovery
                  </Link>
                )}
                <button
                  onClick={() => void handleCreateBackup()}
                  disabled={creatingBackup}
                  className="inline-flex items-center gap-2 px-3 py-1.5 rounded-md text-sm font-medium bg-industrial-600 hover:bg-industrial-500 text-white disabled:opacity-50 disabled:cursor-not-allowed transition-colors"
                >
                  {creatingBackup ? <Loader2 size={14} className="animate-spin" /> : <Download size={14} />}
                  Create Backup
                </button>
              </div>
            </div>

            <div className="px-5 py-4">
              <p className="text-sm text-gray-400 mb-4">
                SQLite <code className="text-xs bg-gray-800 px-1 py-0.5 rounded">VACUUM INTO</code> creates a consistent hot backup, then EdgeGateway validates SQLite health and writes SHA-256 release metadata. Artifacts are stored in <code className="text-xs bg-gray-800 px-1 py-0.5 rounded">/data/backups</code>.
              </p>

              {!hasRole("admin") && (
                <div className="mb-4 flex items-start gap-2 rounded-md border border-amber-800/40 bg-amber-950/20 p-3 text-xs text-amber-200">
                  <ShieldCheck size={15} className="mt-0.5 shrink-0" />
                  Restore execution is Admin-only and uses System → Recovery with preflight, immutable staging and explicit restart-bound execution.
                </div>
              )}

              {backupError && (
                <div className="flex items-start gap-2 p-3 mb-4 rounded-md bg-red-500/10 border border-red-500/20 text-sm text-red-400">
                  <AlertTriangle size={16} className="shrink-0 mt-0.5" /> {backupError}
                </div>
              )}

              <div className="rounded-md border border-gray-800">
                <div className="grid grid-cols-12 gap-3 px-4 py-2 text-xs font-medium text-gray-500 bg-gray-900/50 border-b border-gray-800">
                  <div className="col-span-5">Filename</div>
                  <div className="col-span-2">Integrity</div>
                  <div className="col-span-2">Size</div>
                  <div className="col-span-3">Created</div>
                </div>

                <div className="max-h-64 overflow-y-auto">
                  {loadingBackups ? (
                    <div className="flex items-center justify-center py-10"><Loader2 size={20} className="animate-spin text-gray-500" /></div>
                  ) : backups.length === 0 ? (
                    <div className="flex flex-col items-center justify-center py-10 text-gray-500 gap-2">
                      <Database size={32} className="opacity-30" />
                      <p className="text-sm">No backups yet</p>
                      <p className="text-xs">Create the first verified recovery point.</p>
                    </div>
                  ) : backups.map((backup) => (
                    <div key={backup.fileName} className="grid grid-cols-12 gap-3 px-4 py-3 items-center text-sm border-b border-gray-800/50 last:border-0 hover:bg-gray-900/30 transition">
                      <div className="col-span-5 flex min-w-0 items-center gap-2">
                        <Database size={14} className="text-industrial-400 shrink-0" />
                        <span className="truncate font-mono text-xs" title={backup.fileName}>{backup.fileName}</span>
                      </div>
                      <div className="col-span-2">
                        <span className={`rounded border px-2 py-0.5 text-[10px] ${backup.verified === true ? "border-emerald-800 text-emerald-300" : "border-red-800 text-red-300"}`} title={backup.integrityError ?? undefined}>
                          {backup.verified === true ? "VERIFIED" : "INVALID"}
                        </span>
                      </div>
                      <div className="col-span-2 text-gray-400">{formatBytes(backup.sizeBytes)}</div>
                      <div className="col-span-3 text-gray-500 text-xs">{formatDate(backup.createdAt)}</div>
                    </div>
                  ))}
                </div>
              </div>

              <div className="mt-3 flex justify-end">
                <button
                  onClick={() => void fetchBackups()}
                  disabled={loadingBackups}
                  className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded text-sm text-gray-400 hover:text-gray-200 hover:bg-gray-800/60 disabled:opacity-50 transition-colors"
                >
                  <RefreshCw size={14} className={loadingBackups ? "animate-spin" : ""} /> Refresh
                </button>
              </div>
            </div>
          </div>

          <div className="rounded-lg border border-gray-800 bg-gray-950/60 backdrop-blur">
            <div className="flex items-center justify-between gap-3 px-5 py-4 border-b border-gray-800">
              <div className="flex items-center gap-3">
                <Clock className="h-5 w-5 text-industrial-500" />
                <h2 className="text-base font-semibold text-gray-100">Data Retention Policy</h2>
              </div>
              <button
                onClick={() => void fetchRetention()}
                disabled={loadingRetention || savingRetention}
                className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded text-xs text-gray-400 hover:text-gray-200 hover:bg-gray-800/60 disabled:opacity-50 transition-colors"
                title="Reload effective retention policy"
              >
                <RefreshCw size={13} className={loadingRetention ? "animate-spin" : ""} /> Reload
              </button>
            </div>

            <div className="px-5 py-4 space-y-4">
              <p className="text-sm text-gray-400">
                Configure automatic purge of historical time-series data. Dual-threshold enforcement combines maximum age with disk-capacity emergency purge.
              </p>

              {retentionError && (
                <div className="flex items-start gap-2 p-3 rounded-md bg-red-500/10 border border-red-500/20 text-sm text-red-400">
                  <AlertTriangle size={16} className="shrink-0 mt-0.5" /> {retentionError}
                </div>
              )}

              {loadingRetention && (
                <div className="flex items-center gap-2 text-sm text-gray-500"><Loader2 size={14} className="animate-spin" /> Loading effective retention policy…</div>
              )}

              <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                <div className="space-y-1.5">
                  <label className="text-sm font-medium text-gray-300">Max Age (days)</label>
                  <input
                    type="number"
                    min={1}
                    max={3650}
                    value={retentionDays ?? ""}
                    disabled={loadingRetention}
                    onChange={(e) => setRetentionDays(e.target.value === "" ? null : Number(e.target.value))}
                    className="w-full px-3 py-2 rounded-md bg-gray-900 border border-gray-700 text-gray-200 font-mono text-sm focus:border-industrial-500 focus:ring-1 focus:ring-industrial-500 outline-none disabled:opacity-50"
                  />
                  <p className="text-xs text-gray-500">Data older than this will be purged automatically.</p>
                </div>

                <div className="space-y-1.5">
                  <label className="text-sm font-medium text-gray-300">Storage Path</label>
                  <input
                    type="text"
                    value={diskPath}
                    disabled={loadingRetention}
                    onChange={(e) => setDiskPath(e.target.value)}
                    className="w-full px-3 py-2 rounded-md bg-gray-900 border border-gray-700 text-gray-200 font-mono text-sm focus:border-industrial-500 focus:ring-1 focus:ring-industrial-500 outline-none disabled:opacity-50"
                  />
                  <p className="text-xs text-gray-500">Monitored disk path for capacity emergency purge.</p>
                </div>
              </div>

              <button
                onClick={() => void handleSaveRetention()}
                disabled={!canSaveRetention}
                className="inline-flex items-center gap-2 px-4 py-2 rounded-md text-sm font-medium bg-industrial-600 hover:bg-industrial-500 text-white disabled:opacity-50 disabled:cursor-not-allowed transition-colors"
              >
                {savingRetention ? <Loader2 size={14} className="animate-spin" /> : <CheckCircle2 size={14} />}
                Save Retention Policy
              </button>

              <div className="flex items-start gap-2 p-3 rounded-md bg-yellow-500/10 border border-yellow-500/20 text-xs">
                <AlertTriangle size={14} className="text-yellow-400 shrink-0 mt-0.5" />
                <div>
                  <p className="text-yellow-300 font-medium">Dual-Threshold Purge Engine</p>
                  <p className="text-yellow-400/70 mt-0.5">
                    Emergency purge triggers when disk usage exceeds 85% capacity, overriding the time-based policy. Critical alarms are preserved for 30 days minimum.
                  </p>
                </div>
              </div>
            </div>
          </div>

          <SmtpSettingsCard />
          {hasRole("admin") && <ApprovalSettingsCard />}
        </>
      )}
    </div>
  );
}

function TabBtn({ active, onClick, children }: { active: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      onClick={onClick}
      className={`px-4 py-2 text-sm font-medium border-b-2 -mb-px transition-colors ${active ? "border-industrial-500 text-white" : "border-transparent text-gray-500 hover:text-gray-300"}`}
    >
      {children}
    </button>
  );
}
