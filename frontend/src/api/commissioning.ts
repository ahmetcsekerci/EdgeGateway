import { apiRequest } from "./httpClient";
import type { SerializedEnum } from "./migrations";

export const CommissioningProjectState = {
  Draft: 0,
  InProgress: 1,
  ReadyForCutover: 2,
  CutoverInProgress: 3,
  Commissioned: 4,
  Cancelled: 5,
} as const;

export const CommissioningChecklistPhase = {
  Fat: 0,
  Sat: 1,
} as const;

export const CommissioningGateStatus = {
  Passed: 0,
  Blocked: 1,
  ManualPending: 2,
  NotApplicable: 3,
} as const;

export interface CommissioningChecklistItem {
  id: string;
  projectId: string;
  phase: SerializedEnum;
  title: string;
  required: boolean;
  completed: boolean;
  completedBy: string | null;
  completedAtUtc: string | null;
  note: string | null;
}

export interface CommissioningProject {
  id: string;
  name: string;
  siteId: string;
  migrationProjectId: string;
  responsibleEngineer: string;
  changeTicket: string;
  state: SerializedEnum;
  createdAtUtc: string;
  updatedAtUtc: string;
  commissionedAtUtc: string | null;
  commissionedBy: string | null;
  cancelledBy: string | null;
  cancelledAtUtc: string | null;
  cancellationReason: string | null;
  checklist: CommissioningChecklistItem[];
}

export interface CommissioningReadinessGate {
  key: string;
  title: string;
  status: SerializedEnum;
  detail: string;
  evidenceCount: number;
  targetPath: string | null;
}

export interface CommissioningReadinessReport {
  projectId: string;
  generatedAtUtc: string;
  state: SerializedEnum;
  readyForCutover: boolean;
  commissioned: boolean;
  blockers: string[];
  gates: CommissioningReadinessGate[];
}

export interface CommissioningEvent {
  id: number;
  projectId: string;
  atUtc: string;
  actor: string;
  action: string;
  detail: string;
}

export interface CreateCommissioningProjectInput {
  name: string;
  siteId: string;
  migrationProjectId: string;
  responsibleEngineer: string;
  changeTicket: string;
}

export interface SiteSummary {
  id: string;
  name: string;
}

export function commissioningStateName(value: SerializedEnum): string {
  if (typeof value === "string" && Number.isNaN(Number(value))) return value;
  switch (Number(value)) {
    case CommissioningProjectState.Draft: return "Draft";
    case CommissioningProjectState.InProgress: return "In progress";
    case CommissioningProjectState.ReadyForCutover: return "Ready for cutover";
    case CommissioningProjectState.CutoverInProgress: return "Cutover in progress";
    case CommissioningProjectState.Commissioned: return "Commissioned";
    case CommissioningProjectState.Cancelled: return "Cancelled";
    default: return String(value);
  }
}

export function commissioningGateStatusName(value: SerializedEnum): string {
  if (typeof value === "string" && Number.isNaN(Number(value))) return value;
  switch (Number(value)) {
    case CommissioningGateStatus.Passed: return "Passed";
    case CommissioningGateStatus.Blocked: return "Blocked";
    case CommissioningGateStatus.ManualPending: return "Manual pending";
    case CommissioningGateStatus.NotApplicable: return "Not applicable";
    default: return String(value);
  }
}

export function commissioningPhaseIs(value: SerializedEnum, expected: number, name: string): boolean {
  return Number(value) === expected || String(value).toLowerCase() === name.toLowerCase();
}

export const listCommissioningProjects = () =>
  apiRequest<CommissioningProject[]>("/commissioning/projects/");

export const getCommissioningProject = (id: string) =>
  apiRequest<CommissioningProject>(`/commissioning/projects/${encodeURIComponent(id)}`);

export const getCommissioningReadiness = (id: string) =>
  apiRequest<CommissioningReadinessReport>(`/commissioning/projects/${encodeURIComponent(id)}/readiness`);

export const getCommissioningEvents = (id: string) =>
  apiRequest<CommissioningEvent[]>(`/commissioning/projects/${encodeURIComponent(id)}/events`);

export const createCommissioningProject = (input: CreateCommissioningProjectInput) =>
  apiRequest<CommissioningProject>("/commissioning/projects/", {
    method: "POST",
    body: JSON.stringify(input),
  });

export const updateCommissioningChecklist = (projectId: string, itemId: string, completed: boolean, note?: string) =>
  apiRequest<CommissioningProject>(`/commissioning/projects/${encodeURIComponent(projectId)}/checklist/${encodeURIComponent(itemId)}`, {
    method: "PUT",
    body: JSON.stringify({ completed, note: note ?? null }),
  });

export const refreshCommissioningState = (id: string) =>
  apiRequest<CommissioningProject>(`/commissioning/projects/${encodeURIComponent(id)}/refresh-state`, {
    method: "POST",
    body: "{}",
  });

export const cancelCommissioningProject = (id: string, reason: string) =>
  apiRequest<CommissioningProject>(`/commissioning/projects/${encodeURIComponent(id)}/cancel`, {
    method: "POST",
    body: JSON.stringify({ reason }),
  });

export const listCommissioningSites = () => apiRequest<SiteSummary[]>("/sites");
