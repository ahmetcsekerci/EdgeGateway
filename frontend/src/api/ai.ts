// =====================================================
// EdgeGateway — AI Operations API client (Phase 5)
// =====================================================

// ----------------------------------------------------- request helper

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

async function req<T>(path: string, init?: RequestInit): Promise<T> {
  const headers: Record<string, string> = {
    "Content-Type": "application/json",
    ...(init?.headers as Record<string, string> | undefined),
  };

  const token = localStorage.getItem(TOKEN_KEY);
  if (token) headers["Authorization"] = `Bearer ${token}`;

  const res = await fetch(`${BASE}${path}`, { headers, ...init });

  if (!res.ok) {
    const text = await res.text().catch(() => "");
    const message = `API ${res.status} (${path}): ${text}`;
    console.error(message);
    throw new Error(message);
  }

  if (res.status === 204) return undefined as T;
  const text = await res.text();
  if (!text) return undefined as T;
  return JSON.parse(text) as T;
}

// ----------------------------------------------------- AI Status

export interface AiStatusResponse {
  llmConfigured: boolean;
  model: string | null;
  engine: string;
  notice: string | null;
}

export const getAiStatus = () => req<AiStatusResponse>("/ai/status");

// ----------------------------------------------------- Anomaly Detection

export interface AnomalyScoreRequest {
  tagId: string;
  value: number;
  timestamp?: string;
}

export interface AnomalyScoreResponse {
  tagId: string;
  timestamp: string;
  value: number;
  isAnomaly: boolean;
  isWarning: boolean;
  modifiedZScore: number | null;
  median: number | null;
  mad: number | null;
  sampleCount: number;
}

export const scoreAnomaly = (body: AnomalyScoreRequest) =>
  req<AnomalyScoreResponse>("/ai/anomaly/score", {
    method: "POST",
    body: JSON.stringify(body),
  });

export interface AnomalyStatsResponse {
  tagId: string;
  sampleCount: number;
  median: number;
  mad: number;
  min: number;
  max: number;
  mean: number;
  stdDev: number;
  cv: number;
}

export const getAnomalyStats = (tagId: string) =>
  req<AnomalyStatsResponse>(`/ai/anomaly/stats/${encodeURIComponent(tagId)}`);

// ----------------------------------------------------- Natural Language Query

export interface NlQueryRequest {
  question: string;
}

export interface NlQueryResponse {
  question: string;
  answer: string;
  data?: unknown[];
  error?: string;
  engine: string;
  elapsedMs: number;
}

export const naturalLanguageQuery = (body: NlQueryRequest) =>
  req<NlQueryResponse>("/ai/query", {
    method: "POST",
    body: JSON.stringify(body),
  });

// ----------------------------------------------------- Alarm Rationalization

export interface AlarmRationalizationRequest {
  windowMinutes: number;
}

export interface AlarmRationalizationResponse {
  title: string;
  totalEvents: number;
  windowMinutes: number;
  conclusion: string;
  rootCauses?: { tagId: string; reason: string }[];
  cascades?: { tagId: string; triggeredBy: string }[];
  severityScore?: number;
  recommendations?: string[];
}

export const alarmRationalization = (body: AlarmRationalizationRequest) =>
  req<AlarmRationalizationResponse>("/ai/alarm-rationalization", {
    method: "POST",
    body: JSON.stringify(body),
  });
