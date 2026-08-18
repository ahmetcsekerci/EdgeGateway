import { apiRequest } from "./httpClient";

export const MigrationProjectState = {
  Draft: 0,
  Shadow: 1,
  ReadyForReview: 2,
  Approved: 3,
  Archived: 4,
} as const;

export const ShadowParityStatus = {
  Passing: 0,
  Diverged: 1,
  MissingReference: 2,
  MissingEdgeValue: 3,
  StaleReference: 4,
  StaleEdgeValue: 5,
  BadEdgeQuality: 6,
} as const;

export type SerializedEnum = number | string;

export interface MigrationProject {
  id: string;
  name: string;
  sourceSystem: string;
  scope: string;
  state: SerializedEnum;
  requiredParityPercent: number;
  requiredCoveragePercent: number;
  createdAt: string;
  updatedAt: string;
}

export interface ShadowTagMapping {
  id?: string;
  projectId?: string;
  legacyTag: string;
  edgeTagId: string;
  absoluteTolerance: number;
  relativeTolerancePercent: number;
  maxAgeSeconds: number;
  enabled: boolean;
  engineeringUnit: string;
  updatedAt?: string;
}

export interface ShadowReferenceSample {
  legacyTag: string;
  value: number;
  timestamp: string;
  quality: string;
}

export interface ShadowParityItem {
  mappingId: string;
  legacyTag: string;
  edgeTagId: string;
  engineeringUnit: string;
  status: SerializedEnum;
  referenceValue: number | null;
  edgeValue: number | null;
  referenceTimestamp: string | null;
  edgeTimestamp: string | null;
  absoluteError: number | null;
  relativeErrorPercent: number | null;
  allowedError: number;
  detail: string | null;
}

export interface ShadowParityReport {
  projectId: string;
  generatedAt: string;
  mappingCount: number;
  comparableCount: number;
  passingCount: number;
  divergedCount: number;
  coveragePercent: number;
  parityPercent: number;
  meetsCutoverGate: boolean;
  requiredCoveragePercent: number;
  requiredParityPercent: number;
  items: ShadowParityItem[];
}

export interface CreateMigrationProjectInput {
  name: string;
  sourceSystem: string;
  scope?: string;
  requiredParityPercent?: number;
  requiredCoveragePercent?: number;
}

export function migrationStateName(state: SerializedEnum): string {
  if (typeof state === "string" && Number.isNaN(Number(state))) return state;
  switch (Number(state)) {
    case MigrationProjectState.Draft: return "Draft";
    case MigrationProjectState.Shadow: return "Shadow";
    case MigrationProjectState.ReadyForReview: return "Ready for review";
    case MigrationProjectState.Approved: return "Approved";
    case MigrationProjectState.Archived: return "Archived";
    default: return String(state);
  }
}

export function isShadowState(state: SerializedEnum): boolean {
  return Number(state) === MigrationProjectState.Shadow || String(state).toLowerCase() === "shadow";
}

export function isDraftState(state: SerializedEnum): boolean {
  return Number(state) === MigrationProjectState.Draft || String(state).toLowerCase() === "draft";
}

export function parityStatusName(status: SerializedEnum): string {
  if (typeof status === "string" && Number.isNaN(Number(status))) return status;
  switch (Number(status)) {
    case ShadowParityStatus.Passing: return "Passing";
    case ShadowParityStatus.Diverged: return "Diverged";
    case ShadowParityStatus.MissingReference: return "Missing reference";
    case ShadowParityStatus.MissingEdgeValue: return "Missing Edge value";
    case ShadowParityStatus.StaleReference: return "Stale reference";
    case ShadowParityStatus.StaleEdgeValue: return "Stale Edge value";
    case ShadowParityStatus.BadEdgeQuality: return "Bad Edge quality";
    default: return String(status);
  }
}

export const listMigrationProjects = () => apiRequest<MigrationProject[]>("/migrations/");
export const getMigrationProject = (id: string) => apiRequest<MigrationProject>(`/migrations/${encodeURIComponent(id)}`);
export const createMigrationProject = (input: CreateMigrationProjectInput) => apiRequest<MigrationProject>("/migrations/", {
  method: "POST",
  body: JSON.stringify(input),
});
export const getMigrationMappings = (id: string) => apiRequest<ShadowTagMapping[]>(`/migrations/${encodeURIComponent(id)}/mappings`);
export const replaceMigrationMappings = (id: string, mappings: ShadowTagMapping[]) => apiRequest<ShadowTagMapping[]>(`/migrations/${encodeURIComponent(id)}/mappings`, {
  method: "PUT",
  body: JSON.stringify({ mappings }),
});
export const startMigrationShadow = (id: string) => apiRequest<MigrationProject>(`/migrations/${encodeURIComponent(id)}/start-shadow`, {
  method: "POST",
  body: "{}",
});
export const ingestMigrationReferenceSamples = (id: string, samples: ShadowReferenceSample[]) => apiRequest<{ accepted: number }>(`/migrations/${encodeURIComponent(id)}/reference-samples`, {
  method: "POST",
  body: JSON.stringify({ samples }),
});
export const getMigrationParity = (id: string) => apiRequest<ShadowParityReport>(`/migrations/${encodeURIComponent(id)}/parity`);
