import { apiRequest } from "./httpClient";

export interface EvidenceReference {
  id: string;
  kind: string;
  at: string;
  summary: string;
  sourcePath: string;
}

export interface InvestigationContext {
  question: string;
  evidence: EvidenceReference[];
  windowStart: string;
  windowEnd: string;
  coverage: number;
  coverageGaps: string[];
}

export interface AdvisoryResponse {
  observedFacts: string[];
  hypotheses: string[];
  citations: EvidenceReference[];
  confidence: number;
  humanReviewRequired: string[];
}

export interface OperationsInvestigationResult {
  context: InvestigationContext;
  advisory: AdvisoryResponse;
}

export interface OperationsInvestigationRequest {
  question: string;
  from?: string;
  to?: string;
  assetId?: string;
  maximumEvidence?: number;
}

export function investigateOperations(request: OperationsInvestigationRequest) {
  return apiRequest<OperationsInvestigationResult>("/ai/operations-investigate", {
    method: "POST",
    body: JSON.stringify(request),
  });
}
