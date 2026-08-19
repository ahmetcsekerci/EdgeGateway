import { apiRequest } from "./httpClient";
import type { SerializedEnum } from "./migrations";

export const CutoverState = {
  Draft: 0,
  ShadowQualified: 1,
  ReadyForApproval: 2,
  Approved: 3,
  CutoverInProgress: 4,
  PostCutoverValidation: 5,
  Accepted: 6,
  RolledBack: 7,
  Cancelled: 8,
} as const;

export const CutoverChecklistPhase = {
  PreCutover: 0,
  PostCutover: 1,
} as const;

export interface CutoverEvidenceSnapshot {
  capturedAtUtc: string;
  mappingCount: number;
  comparableCount: number;
  passingCount: number;
  divergedCount: number;
  coveragePercent: number;
  parityPercent: number;
  requiredCoveragePercent: number;
  requiredParityPercent: number;
  meetsCutoverGate: boolean;
}

export interface CutoverChecklistItem {
  id: string;
  cutoverId: string;
  phase: SerializedEnum;
  title: string;
  required: boolean;
  completed: boolean;
  completedBy: string | null;
  completedAtUtc: string | null;
  note: string | null;
}

export interface CutoverPlan {
  id: string;
  migrationProjectId: string;
  state: SerializedEnum;
  responsibleEngineer: string;
  changeTicket: string;
  plannedWindowStartUtc: string;
  plannedWindowEndUtc: string;
  externalAuthorityTransferProcedure: string;
  rollbackPlan: string;
  approvedBy: string | null;
  approvedAtUtc: string | null;
  startedBy: string | null;
  startedAtUtc: string | null;
  authorityTransferConfirmedBy: string | null;
  authorityTransferConfirmedAtUtc: string | null;
  authorityTransferNote: string | null;
  acceptedBy: string | null;
  acceptedAtUtc: string | null;
  rolledBackBy: string | null;
  rolledBackAtUtc: string | null;
  rollbackReason: string | null;
  latestEvidence: CutoverEvidenceSnapshot | null;
  approvalEvidence: CutoverEvidenceSnapshot | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  checklist: CutoverChecklistItem[];
}

export interface CutoverEvent {
  id: number;
  cutoverId: string;
  atUtc: string;
  actor: string;
  action: string;
  fromState: string;
  toState: string;
  detail: string;
}

export interface CreateCutoverInput {
  responsibleEngineer: string;
  changeTicket: string;
  plannedWindowStartUtc: string;
  plannedWindowEndUtc: string;
  externalAuthorityTransferProcedure: string;
  rollbackPlan: string;
}

function cutoverPath(projectId: string): string {
  return `/migrations/${encodeURIComponent(projectId)}/cutover`;
}

export function cutoverStateName(value: SerializedEnum): string {
  if (typeof value === "string" && Number.isNaN(Number(value))) return value;
  switch (Number(value)) {
    case CutoverState.Draft: return "Draft";
    case CutoverState.ShadowQualified: return "Shadow qualified";
    case CutoverState.ReadyForApproval: return "Ready for approval";
    case CutoverState.Approved: return "Approved";
    case CutoverState.CutoverInProgress: return "Cutover in progress";
    case CutoverState.PostCutoverValidation: return "Post-cutover validation";
    case CutoverState.Accepted: return "Accepted";
    case CutoverState.RolledBack: return "Rolled back";
    case CutoverState.Cancelled: return "Cancelled";
    default: return String(value);
  }
}

export function cutoverStateIs(value: SerializedEnum, expected: number, expectedName: string): boolean {
  return Number(value) === expected || String(value).toLowerCase() === expectedName.toLowerCase();
}

export function checklistPhaseName(value: SerializedEnum): "Pre-cutover" | "Post-cutover" {
  if (Number(value) === CutoverChecklistPhase.PostCutover || String(value).toLowerCase() === "postcutover") return "Post-cutover";
  return "Pre-cutover";
}

export const getCutoverPlan = (projectId: string) =>
  apiRequest<CutoverPlan | null>(`${cutoverPath(projectId)}/`);

export const getCutoverEvents = (projectId: string) =>
  apiRequest<CutoverEvent[]>(`${cutoverPath(projectId)}/events`);

export const createCutoverPlan = (projectId: string, input: CreateCutoverInput) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/`, {
    method: "POST",
    body: JSON.stringify(input),
  });

export const qualifyCutoverShadow = (projectId: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/qualify`, { method: "POST", body: "{}" });

export const updateCutoverChecklist = (projectId: string, itemId: string, completed: boolean, note?: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/checklist/${encodeURIComponent(itemId)}`, {
    method: "PUT",
    body: JSON.stringify({ completed, note: note ?? null }),
  });

export const markCutoverReady = (projectId: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/ready`, { method: "POST", body: "{}" });

export const approveCutover = (projectId: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/approve`, { method: "POST", body: "{}" });

export const startCutover = (projectId: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/start`, { method: "POST", body: "{}" });

export const confirmCutoverAuthorityTransfer = (projectId: string, note: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/confirm-authority-transfer`, {
    method: "POST",
    body: JSON.stringify({ note }),
  });

export const acceptCutover = (projectId: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/accept`, { method: "POST", body: "{}" });

export const rollbackCutover = (projectId: string, reason: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/rollback`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });

export const cancelCutover = (projectId: string, reason: string) =>
  apiRequest<CutoverPlan>(`${cutoverPath(projectId)}/cancel`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });
