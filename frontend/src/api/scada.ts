// =====================================================
// EdgeGateway — SCADA/HMI API types + client
// C# karşılıkları: src/EdgeGateway.Core/Models/ScadaModels.cs
//                  src/EdgeGateway.Host/Scada/ScadaEndpoints.cs
// =====================================================

import type { DataPoint } from "./types";

// ----------------------------------------------------- sabitler

export const LAYOUT_TYPES = {
  ScadaProcess: "scada_process",
  ExecutiveDashboard: "executive_dashboard",
} as const;

export type LayoutType = (typeof LAYOUT_TYPES)[keyof typeof LAYOUT_TYPES];

export type AlarmSeverity = "Info" | "Warning" | "Critical";

export type AlarmType =
  | "HighHigh"
  | "High"
  | "Low"
  | "LowLow"
  | "DigitalMatch";

export type AlarmState =
  | "ActiveUnack"
  | "ActiveAck"
  | "ClearedUnack"
  | "ClearedAck";

export const isAlarmActive = (s: AlarmState) =>
  s === "ActiveUnack" || s === "ActiveAck";

export const isAlarmUnacked = (s: AlarmState) =>
  s === "ActiveUnack" || s === "ClearedUnack";

export const severityRank = (s: AlarmSeverity): number =>
  s === "Critical" ? 3 : s === "Warning" ? 2 : 1;

// ----------------------------------------------------- tipler

export interface ScadaLayout {
  id: string;
  name: string;
  type: LayoutType;
  isDefault: boolean;
  /** Widget dizisinin JSON metni. Tasarımcı serileştirir. */
  layoutJson: string;
  updatedAt: string;
}

export interface ScadaAlarmRule {
  id: string;
  tagId: string;
  name: string;
  severity: AlarmSeverity;
  alarmType: AlarmType;
  thresholdValue: number;
  deadband: number;
  isEnabled: boolean;
  notifyEmail: boolean;
  createdAt?: string;
  updatedAt?: string;
}

export interface ScadaAlarmEvent {
  id: number;
  ruleId: string;
  tagId: string;
  ruleName: string;
  severity: AlarmSeverity;
  alarmType: AlarmType;
  state: AlarmState;
  valueAtTrigger: number;
  thresholdValue: number;
  triggeredAt: string;
  clearedAt: string | null;
  acknowledgedAt: string | null;
  acknowledgedBy: string | null;
}

export interface ScadaAlarmSummary {
  criticalActive: number;
  warningActive: number;
  infoActive: number;
  totalToday: number;
  unacknowledged: number;
}

export interface SmtpSettingsDto {
  host: string;
  port: number;
  useSsl: boolean;
  username: string;
  /** Yalnızca yazma; sunucu asla geri döndürmez. */
  password?: string | null;
  fromEmail: string;
  fromName: string;
  recipients: string;
  enabled: boolean;
  hasPassword: boolean;
}

export interface SmtpSendResult {
  success: boolean;
  message: string;
  recipientCount: number;
  elapsedMs: number;
}

export interface TrendSeries {
  tagId: string;
  rawCount: number;
  min: number;
  max: number;
  avg: number;
  last: number;
  points: DataPoint[];
}

export interface TrendResponse {
  from: string;
  to: string;
  maxPoints: number;
  series: TrendSeries[];
}

// ----------------------------------------------------- istek yardımcısı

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

// ----------------------------------------------------- düzenler

export const getLayouts = (type?: LayoutType) =>
  req<ScadaLayout[]>(`/layouts${type ? `?type=${encodeURIComponent(type)}` : ""}`);

export const getLayout = (id: string) =>
  req<ScadaLayout>(`/layouts/${encodeURIComponent(id)}`);

export const getDefaultLayout = (type: LayoutType) =>
  req<ScadaLayout | undefined>(`/layouts/default/${encodeURIComponent(type)}`);

export const saveLayout = (layout: Partial<ScadaLayout>) =>
  req<ScadaLayout>("/layouts", { method: "POST", body: JSON.stringify(layout) });

export const setDefaultLayout = (id: string) =>
  req<void>(`/layouts/${encodeURIComponent(id)}/default`, { method: "POST" });

export const deleteLayout = (id: string) =>
  req<void>(`/layouts/${encodeURIComponent(id)}`, { method: "DELETE" });

// ----------------------------------------------------- alarm kuralları

export const getAlarmRules = () => req<ScadaAlarmRule[]>("/alarm-rules");

export const saveAlarmRule = (rule: Partial<ScadaAlarmRule>) =>
  req<ScadaAlarmRule>("/alarm-rules", {
    method: "POST",
    body: JSON.stringify(rule),
  });

export const deleteAlarmRule = (id: string) =>
  req<void>(`/alarm-rules/${encodeURIComponent(id)}`, { method: "DELETE" });

// ----------------------------------------------------- alarm olayları

export const getActiveAlarms = () =>
  req<ScadaAlarmEvent[]>("/alarm-events/active");

export const getAlarmHistory = (limit = 200) =>
  req<ScadaAlarmEvent[]>(`/alarm-events/history?limit=${limit}`);

export const getAlarmSummary = () =>
  req<ScadaAlarmSummary>("/alarm-events/summary");

export const acknowledgeAlarm = (id: number, acknowledgedBy?: string) =>
  req<ScadaAlarmEvent>(`/alarm-events/${id}/ack`, {
    method: "POST",
    body: JSON.stringify({ acknowledgedBy }),
  });

export const acknowledgeAllAlarms = (acknowledgedBy?: string) =>
  req<{ acknowledged: number }>("/alarm-events/ack-all", {
    method: "POST",
    body: JSON.stringify({ acknowledgedBy }),
  });

// ----------------------------------------------------- SMTP

export const getSmtpSettings = () => req<SmtpSettingsDto>("/smtp");

export const saveSmtpSettings = (settings: Partial<SmtpSettingsDto>) =>
  req<SmtpSettingsDto>("/smtp", {
    method: "PUT",
    body: JSON.stringify(settings),
  });

export const testSmtp = (settings?: Partial<SmtpSettingsDto>) =>
  req<SmtpSendResult>("/smtp/test", {
    method: "POST",
    body: JSON.stringify(settings ?? {}),
  });

// ----------------------------------------------------- geçmiş / trend

export function getTrend(
  tagIds: string[],
  fromIso: string,
  toIso: string,
  maxPoints = 1000,
): Promise<TrendResponse> {
  const params = new URLSearchParams({
    tagIds: tagIds.join(","),
    from: fromIso,
    to: toIso,
    maxPoints: String(maxPoints),
  });
  return req<TrendResponse>(`/history/trend?${params.toString()}`);
}
