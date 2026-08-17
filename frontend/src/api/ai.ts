import { handleUnauthorizedResponse } from "./httpClient";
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

  handleUnauthorizedResponse(res);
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

// ----------------------------------------------------- Anomaly History Analysis

export interface AnomalyPoint {
  timestamp: string;
  value: number;
  zScore: number;
  isAnomaly: boolean;
  isWarning: boolean;
}

export interface AnomalyAnalysis {
  tagId: string;
  sampleCount: number;
  mean: number;
  stdDev: number;
  min: number;
  max: number;
  thresholdZ: number;
  anomalyCount: number;
  warningCount: number;
  points: AnomalyPoint[];
  explanation: string;
  engine: string;
}

export const analyzeAnomaly = (tagId: string, limit = 100) =>
  req<AnomalyAnalysis>("/ai/anomaly/analyze", {
    method: "POST",
    body: JSON.stringify({ tagId, limit }),
  });

// ----------------------------------------------------- Natural Language Query
// Matches backend NlQueryResult (rows are heterogeneous dictionaries).

export interface NlQueryRequest {
  question: string;
}

export type NlQueryRow = Record<string, unknown>;

export interface NlQueryResponse {
  question: string;
  interpretedAs: string;
  engine: string;
  rows: NlQueryRow[];
  rowCount: number;
  elapsedMs: number;
}

export const naturalLanguageQuery = (body: NlQueryRequest) =>
  req<NlQueryResponse>("/ai/query", {
    method: "POST",
    body: JSON.stringify(body),
  });

// ----------------------------------------------------- Alarm Rationalization
// Matches backend AlarmRationalizationReport (cluster-based).

export interface AlarmEventEntry {
  id: string;
  tagId: string;
  alarmType: string;
  severity: string;
  thresholdValue: number;
  triggerValue: number;
  occurredAt: string;
  state: string;
  escalatedLevel: number;
}

export interface AlarmCluster {
  rootTagId: string;
  rootAlarmId: string;
  cause: string;
  severityScore: number;
  recommendedActions: string[];
  relatedTagIds: string[];
  events: AlarmEventEntry[];
}

export interface AlarmRationalizationRequest {
  windowMinutes: number;
}

export interface AlarmRationalizationResponse {
  title: string;
  totalEvents: number;
  windowMinutes: number;
  clusters?: AlarmCluster[];
  conclusion: string;
  engine: string;
  generatedAt: string;
}

export const alarmRationalization = (body: AlarmRationalizationRequest) =>
  req<AlarmRationalizationResponse>("/ai/alarm-rationalization", {
    method: "POST",
    body: JSON.stringify(body),
  });
