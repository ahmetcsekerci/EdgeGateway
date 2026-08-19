import { apiRequest } from "./httpClient";

export interface MetricCoverage {
  eligibleRecords: number;
  usedRecords: number;
  missingReason: string | null;
  ratio: number;
}

export interface ReliabilityMetric {
  name: string;
  value: number | null;
  unit: string;
  coverage: MetricCoverage;
}

export interface ParetoItem {
  category: string;
  downtimeMinutes: number;
  incidentCount: number;
}

export interface AssetReliabilityItem {
  assetId: string;
  incidentCount: number;
  openIncidentCount: number;
  resolvedIncidentCount: number;
  downtimeMinutes: number;
  mttrMinutes: number | null;
  latestIncidentAt: string | null;
  status: "Attention" | "Stable" | "InsufficientData" | string;
  mttrCoverage: MetricCoverage;
}

export interface ReliabilityReport {
  from: string;
  to: string;
  incidentCount: number;
  openIncidentCount: number;
  resolvedIncidentCount: number;
  downtimeMinutes: number;
  mttr: ReliabilityMetric;
  downtimePareto: ParetoItem[];
  rootCauses: Record<string, number>;
  assets: AssetReliabilityItem[];
}

export interface ReliabilityQuery {
  from?: string;
  to?: string;
  assetId?: string;
  maximumRecords?: number;
}

export function getReliability(query: ReliabilityQuery = {}) {
  const params = new URLSearchParams();
  if (query.from) params.set("from", query.from);
  if (query.to) params.set("to", query.to);
  if (query.assetId) params.set("assetId", query.assetId);
  if (query.maximumRecords) params.set("maximumRecords", String(query.maximumRecords));
  const suffix = params.size ? `?${params.toString()}` : "";
  return apiRequest<ReliabilityReport>(`/reliability${suffix}`);
}
