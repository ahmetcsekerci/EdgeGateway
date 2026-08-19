import { apiRequest } from "./httpClient";

export interface ReleaseIdentity {
  productMajor: number;
  productMinor: number;
  schemaVersion: number;
}

export interface RecoveryPreflightReport {
  accepted: boolean;
  backupFile: string;
  sha256: string | null;
  sizeBytes: number | null;
  backupCreatedAtUtc: string | null;
  backupRelease: ReleaseIdentity | null;
  currentRelease: ReleaseIdentity;
  compatibility: string;
  error: string | null;
  restoreAlreadyPending: boolean;
}

export interface RecoveryPlan {
  formatVersion: number;
  planId: string;
  backupFile: string;
  sha256: string;
  backupRelease: ReleaseIdentity;
  actor: string;
  reason: string;
  source: string;
  stagedAtUtc: string;
  state: string;
  queuedAtUtc: string | null;
}

export interface PendingRestoreRequest {
  fileName: string;
  sha256: string;
  requestedAtUtc: string;
}

export interface RestoreExecutionResult {
  restoredBackup: string;
  rollbackBackup: string | null;
  sha256: string;
  restoredAtUtc: string;
}

export interface RecoveryStatus {
  phase: string;
  plan: RecoveryPlan | null;
  pendingRestore: PendingRestoreRequest | null;
  lastRestoreResult: RestoreExecutionResult | null;
  rollbackAvailable: boolean;
  rollbackBackup: string | null;
  detail: string | null;
}

export interface RecoveryExecuteResponse {
  planId: string;
  backupFile: string;
  sha256: string;
  requiresRestart: boolean;
  message: string;
}

export interface RecoveryAuditEntry {
  formatVersion: number;
  eventId: string;
  atUtc: string;
  actor: string;
  action: string;
  outcome: string;
  planId: string | null;
  backupFile: string | null;
  sha256: string | null;
  reason: string | null;
  detail: string | null;
  previousHash: string | null;
  entryHash: string;
}

export interface RecoveryAuditHistory {
  entries: RecoveryAuditEntry[];
  integrityValid: boolean;
  integrityError: string | null;
  totalEntries: number;
}

export const getRecoveryStatus = () => apiRequest<RecoveryStatus>("/admin/recovery/status");

export const getRecoveryAuditHistory = (limit = 100) =>
  apiRequest<RecoveryAuditHistory>(`/admin/recovery/history?limit=${Math.max(1, Math.min(500, limit))}`);

export const preflightRecovery = (fileName: string) =>
  apiRequest<RecoveryPreflightReport>("/admin/recovery/preflight", {
    method: "POST",
    body: JSON.stringify({ fileName, reason: "" }),
  });

export const stageRecovery = (fileName: string, reason: string) =>
  apiRequest<RecoveryPlan>("/admin/recovery/stage", {
    method: "POST",
    body: JSON.stringify({ fileName, reason }),
  });

export const executeRecovery = (planId: string) =>
  apiRequest<RecoveryExecuteResponse>("/admin/recovery/execute", {
    method: "POST",
    body: JSON.stringify({ planId }),
    timeoutMs: 30_000,
  });

export const stageLastRollback = (reason: string) =>
  apiRequest<RecoveryPlan>("/admin/recovery/rollback-last/stage", {
    method: "POST",
    body: JSON.stringify({ reason }),
  });
