// =====================================================
// EdgeGateway — Settings Page (Backup & Restore, Retention)
// =====================================================

import { useState, useCallback, useEffect } from "react";
import {
  getBackups,
  createBackup,
  restoreBackup,
  getRuntimeConfig,
  updateRetentionSettings,
} from "@/api/client";
import type { BackupInfo, BackupResult, RetentionConfig } from "@/api/types";
import {
  Download,
  Upload,
  HardDrive,
  RefreshCw,
  Clock,
  AlertTriangle,
  CheckCircle2,
  Loader2,
  Database,
} from "lucide-react";
import SmtpSettingsCard from "@/components/SmtpSettingsCard";
import ApprovalSettingsCard from "@/components/ApprovalSettingsCard";
import UserManagement from "./UserManagement";
import { useAuth } from "@/auth/AuthContext";
import { Link } from "react-router-dom";

function formatBytes(bytes: number): string {
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB"];
  const i = Math.floor(Math.log(bytes) / Math.log(1024));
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
  // Backup state
  const [backups, setBackups] = useState<BackupInfo[]>([]);
  const [loadingBackups, setLoadingBackups] = useState(false);
  const [backupError, setBackupError] = useState<string | null>(null);
  const [creatingBackup, setCreatingBackup] = useState(false);
  const [restoringFile, setRestoringFile] = useState<string | null>(null);
  const [actionFeedback, setActionFeedback] = useState<string | null>(null);

  // Retention config state. Do not seed editable controls with guessed defaults:
  // saving a hard-coded value can silently overwrite the effective runtime policy.
  const [retentionDays, setRetentionDays] = useState<number | null>(null);
  const [diskPath, setDiskPath] = useState("");
  const [retentionError, setRetentionError] = useState<string | null>(null);
  const [loadingRetention, setLoadingRetention] = useState(true);
  const [savingRetention, setSavingRetention] = useState(false);

  const showFeedback = (msg: string) => {
    setActionFeedback(msg);
    setTimeout(() => setActionFeedback(null), 4000);
  };

  // Fetch existing backups
  const fetchBackups = useCallback(async () => {
    setLoadingBackups(true);
    setBackupError(null);
    try {
      const data = await getBackups();
      setBackups(data);
    } catch (err: unknown) {
      setBackupError(
        err instanceof Error ? err.message : "Could not load backups",
      );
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
      // Keep the form uninitialized when the effective config cannot be read.
      // This intentionally prevents an operator from saving guessed values.
      setRetentionDays(null);
      setDiskPath("");
      setRetentionError(
        err instanceof Error
          ? err.message
          : "Could not load the effective retention policy",
      );
    } finally {
      setLoadingRetention(false);
    }
  }, []);

  useEffect(() => {
    fetchBackups();
    fetchRetention();
  }, [fetchBackups, fetchRetention]);

  // Create a new backup
  const handleCreateBackup = async () => {
    setCreatingBackup(true);
    setActionFeedback(null);
    try {
      const result: BackupResult = await createBackup();
      showFeedback(
        `Backup created: ${result.fileName} (${formatBytes(result.sizeBytes)})`,
      );
      await fetchBackups();
    } catch (err: unknown) {
      setBackupError(
        err instanceof Error ? err.message : "Backup creation failed",
      );
    } finally {
      setCreatingBackup(false);
    }
  };

  // Restore from a backup
  const handleRestore = async (fileName: string) => {
    if (
      !window.confirm(
        `Restore gateway database from "${fileName}"?\n\nThe gateway will restart after restore.`,
      )
    ) {
      return;
    }
    setRestoringFile(fileName);
    setActionFeedback(null);
    try {
      await restoreBackup(fileName);
      showFeedback(`Gateway will restore from "${fileName}" on next restart.`);
    } catch (err: unknown) {
      setBackupError(err instanceof Error ? err.message : "Restore failed");
    } finally {
      setRestoringFile(null);
    }
  };

  // Save retention settings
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
      const config: RetentionConfig = {
        retentionDays,
        diskPath: diskPath.trim(),
      };
      const saved = await updateRetentionSettings(config);
      setRetentionDays(saved.retentionDays);
      setDiskPath(saved.diskPath);
      showFeedback("Retention settings saved.");
    } catch (err: unknown) {
      setRetentionError(
        err instanceof Error ? err.message : "Failed to save retention",
      );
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
      {/* Header */}
      <div>
        <h1 className="text-2xl font-bold tracking-tight text-gray-100">
          Settings
        </h1>
        <p className="text-sm text-gray-400 mt-1">
          Gateway configuration, database backups, and retention policies.
        </p>
      </div>

      {/* Tabs — Users tab is Supervisor/Admin only */}
      <div className="flex gap-1 border-b border-gray-800">
        <TabBtn active={tab === "general"} onClick={() => setTab("general")}>
          General
        </TabBtn>
        {hasRole("admin") && (
          <TabBtn active={tab === "users"} onClick={() => setTab("users")}>
            Users
          </TabBtn>
        )}
      </div>

      {tab === "users" && hasRole("admin") && <div className="space-y-4">
        <div className="flex justify-end"><Link to="/app/system/users/org-chart" className="text-sm text-industrial-400 hover:text-industrial-300">View user organization hierarchy</Link></div>
        <UserManagement />
      </div>}

      {tab === "general" && (
        <>
          {/* Action feedback toast */}
      {actionFeedback && (
        <div className="flex items-center gap-2 px-4 py-2 rounded-md bg-industrial-500/10 border border-industrial-500/20 text-sm text-industrial-400">
          <CheckCircle2 size={16} />
          {actionFeedback}
        </div>
      )}

      {/* Backup & Restore */}
      <div className="rounded-lg border border-gray-800 bg-gray-950/60 backdrop-blur">
        {/* Card Header */}
        <div className="flex items-center justify-between px-5 py-4 border-b border-gray-800">
          <div className="flex items-center gap-3">
            <HardDrive className="h-5 w-5 text-industrial-500" />
            <h2 className="text-base font-semibold text-gray-100">
              Database Backup & Restore
            </h2>
          </div>
          <button
            onClick={handleCreateBackup}
            disabled={creatingBackup}
            className="inline-flex items-center gap-2 px-3 py-1.5 rounded-md text-sm font-medium bg-industrial-600 hover:bg-industrial-500 text-white disabled:opacity-50 disabled:cursor-not-allowed transition-colors"
          >
            {creatingBackup ? (
              <Loader2 size={14} className="animate-spin" />
            ) : (
              <Download size={14} />
            )}
            Create Backup
          </button>
        </div>

        {/* Card Body */}
        <div className="px-5 py-4">
          <p className="text-sm text-gray-400 mb-4">
            Uses SQLite VACUUM INTO for consistent hot-backups without blocking
            read operations. Backups are stored in{" "}
            <code className="text-xs bg-gray-800 px-1 py-0.5 rounded">
              /data/backups
            </code>
            .
          </p>

          {backupError && (
            <div className="flex items-start gap-2 p-3 mb-4 rounded-md bg-red-500/10 border border-red-500/20 text-sm text-red-400">
              <AlertTriangle size={16} className="shrink-0 mt-0.5" />
              {backupError}
            </div>
          )}

          {/* Backups table */}
          <div className="rounded-md border border-gray-800">
            <div className="grid grid-cols-12 gap-3 px-4 py-2 text-xs font-medium text-gray-500 bg-gray-900/50 border-b border-gray-800">
              <div className="col-span-5">Filename</div>
              <div className="col-span-3">Size</div>
              <div className="col-span-3">Created</div>
              <div className="col-span-1 text-right">Restore</div>
            </div>

            <div className="max-h-64 overflow-y-auto">
              {loadingBackups ? (
                <div className="flex items-center justify-center py-10">
                  <Loader2 size={20} className="animate-spin text-gray-500" />
                </div>
              ) : backups.length === 0 ? (
                <div className="flex flex-col items-center justify-center py-10 text-gray-500 gap-2">
                  <Database size={32} className="opacity-30" />
                  <p className="text-sm">No backups yet</p>
                  <p className="text-xs">Create your first database backup.</p>
                </div>
              ) : (
                backups.map((b) => (
                  <div
                    key={b.fileName}
                    className="grid grid-cols-12 gap-3 px-4 py-3 items-center text-sm border-b border-gray-800/50 last:border-0 hover:bg-gray-900/30 transition"
                  >
                    <div className="col-span-5 flex items-center gap-2">
                      <Database
                        size={14}
                        className="text-industrial-400 shrink-0"
                      />
                      <span className="font-mono text-xs truncate">
                        {b.fileName}
                      </span>
                    </div>
                    <div className="col-span-3 text-gray-400">
                      {formatBytes(b.sizeBytes)}
                    </div>
                    <div className="col-span-3 text-gray-500 text-xs">
                      {formatDate(b.createdAt)}
                    </div>
                    <div className="col-span-1 flex justify-end">
                      <button
                        onClick={() => handleRestore(b.fileName)}
                        disabled={restoringFile === b.fileName}
                        className="p-1.5 rounded hover:bg-gray-800 text-gray-400 hover:text-gray-200 disabled:opacity-50 disabled:cursor-not-allowed transition-colors"
                        title={`Restore from ${b.fileName}`}
                      >
                        {restoringFile === b.fileName ? (
                          <Loader2 size={14} className="animate-spin" />
                        ) : (
                          <Upload size={14} />
                        )}
                      </button>
                    </div>
                  </div>
                ))
              )}
            </div>
          </div>

          {/* Refresh */}
          <div className="mt-3 flex justify-end">
            <button
              onClick={fetchBackups}
              disabled={loadingBackups}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded text-sm text-gray-400 hover:text-gray-200 hover:bg-gray-800/60 disabled:opacity-50 transition-colors"
            >
              <RefreshCw
                size={14}
                className={loadingBackups ? "animate-spin" : ""}
              />
              Refresh
            </button>
          </div>
        </div>
      </div>

      {/* Retention Policy */}
      <div className="rounded-lg border border-gray-800 bg-gray-950/60 backdrop-blur">
        {/* Card Header */}
        <div className="flex items-center justify-between gap-3 px-5 py-4 border-b border-gray-800">
          <div className="flex items-center gap-3">
            <Clock className="h-5 w-5 text-industrial-500" />
            <h2 className="text-base font-semibold text-gray-100">
              Data Retention Policy
            </h2>
          </div>
          <button
            onClick={fetchRetention}
            disabled={loadingRetention || savingRetention}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded text-xs text-gray-400 hover:text-gray-200 hover:bg-gray-800/60 disabled:opacity-50 transition-colors"
            title="Reload effective retention policy"
          >
            <RefreshCw
              size={13}
              className={loadingRetention ? "animate-spin" : ""}
            />
            Reload
          </button>
        </div>

        {/* Card Body */}
        <div className="px-5 py-4 space-y-4">
          <p className="text-sm text-gray-400">
            Configure automatic purge of historical time-series data.
            Dual-threshold: time-based (max age) and disk-capacity emergency
            purge.
          </p>

          {retentionError && (
            <div className="flex items-start gap-2 p-3 rounded-md bg-red-500/10 border border-red-500/20 text-sm text-red-400">
              <AlertTriangle size={16} className="shrink-0 mt-0.5" />
              {retentionError}
            </div>
          )}

          {loadingRetention && (
            <div className="flex items-center gap-2 text-sm text-gray-500">
              <Loader2 size={14} className="animate-spin" />
              Loading effective retention policy…
            </div>
          )}

          <div className="grid grid-cols-2 gap-4">
            <div className="space-y-1.5">
              <label className="text-sm font-medium text-gray-300">
                Max Age (days)
              </label>
              <input
                type="number"
                min={1}
                max={3650}
                value={retentionDays ?? ""}
                disabled={loadingRetention}
                onChange={(e) => {
                  const value = e.target.value;
                  setRetentionDays(value === "" ? null : Number(value));
                }}
                className="w-full px-3 py-2 rounded-md bg-gray-900 border border-gray-700 text-gray-200 font-mono text-sm focus:border-industrial-500 focus:ring-1 focus:ring-industrial-500 outline-none disabled:opacity-50"
              />
              <p className="text-xs text-gray-500">
                Data older than this will be purged automatically.
              </p>
            </div>

            <div className="space-y-1.5">
              <label className="text-sm font-medium text-gray-300">
                Storage Path
              </label>
              <input
                type="text"
                value={diskPath}
                disabled={loadingRetention}
                onChange={(e) => setDiskPath(e.target.value)}
                className="w-full px-3 py-2 rounded-md bg-gray-900 border border-gray-700 text-gray-200 font-mono text-sm focus:border-industrial-500 focus:ring-1 focus:ring-industrial-500 outline-none disabled:opacity-50"
              />
              <p className="text-xs text-gray-500">
                Monitored disk path for capacity emergency purge.
              </p>
            </div>
          </div>

          <button
            onClick={handleSaveRetention}
            disabled={!canSaveRetention}
            className="inline-flex items-center gap-2 px-4 py-2 rounded-md text-sm font-medium bg-industrial-600 hover:bg-industrial-500 text-white disabled:opacity-50 disabled:cursor-not-allowed transition-colors"
          >
            {savingRetention ? (
              <Loader2 size={14} className="animate-spin" />
            ) : (
              <CheckCircle2 size={14} />
            )}
            Save Retention Policy
          </button>

          {/* Dual-threshold indicator */}
          <div className="flex items-start gap-2 p-3 rounded-md bg-yellow-500/10 border border-yellow-500/20 text-xs">
            <AlertTriangle
              size={14}
              className="text-yellow-400 shrink-0 mt-0.5"
            />
            <div>
              <p className="text-yellow-300 font-medium">
                Dual-Threshold Purge Engine
              </p>
              <p className="text-yellow-400/70 mt-0.5">
                Emergency purge triggers when disk usage exceeds 85% capacity,
                overriding the time-based policy. Critical alarms are preserved
                for 30 days minimum.
              </p>
            </div>
          </div>
        </div>
      </div>

          {/* SMTP bildirim yapılandırması (SCADA alarm e-postaları). */}
          <SmtpSettingsCard />

          {/* İş emri onay motoru (yalnızca Admin). */}
          {hasRole("admin") && <ApprovalSettingsCard />}
        </>
      )}
    </div>
  );
}

function TabBtn({
  active,
  onClick,
  children,
}: {
  active: boolean;
  onClick: () => void;
  children: React.ReactNode;
}) {
  return (
    <button
      onClick={onClick}
      className={`px-4 py-2 text-sm font-medium border-b-2 -mb-px transition-colors ${
        active
          ? "border-industrial-500 text-white"
          : "border-transparent text-gray-500 hover:text-gray-300"
      }`}
    >
      {children}
    </button>
  );
}
