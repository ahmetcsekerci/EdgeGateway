import { handleUnauthorizedResponse } from "./httpClient";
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

export type AlarmType = "HighHigh" | "High" | "Low" | "LowLow" | "DigitalMatch";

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
export interface ScadaScreen { id:string;name:string;description:string;type:LayoutType;canvasWidth:number;canvasHeight:number;lifecycle?:"Draft"|"Validated"|"Published";draftRevision?:number;publishedRevision:number|null;publishedAt?:string;updatedAt:string; }
export interface ScadaRuntimeBinding {bindingKey:string;tagId?:string;assetId?:string;semanticRole?:string;resolved:boolean;reason?:string}
export interface ScadaRuntimeValue {bindingKey:string;tagId?:string;value?:number;quality?:number;state:"Good"|"Uncertain"|"Bad"|"Stale"|"Unavailable";timestamp?:string;staleAfterMs?:number}
export interface ScadaRuntimeSnapshot {screenId:string;publishedRevision:number;generatedAt:string;bindings:ScadaRuntimeBinding[];values:ScadaRuntimeValue[]}
export interface ScadaValidation { isValid:boolean;candidateRevision:number;issues:{severity:string;code:string;message:string;objectId?:string}[] }
export interface ScadaTemplate {id:string;name:string;kind:"Symbol"|"Faceplate";draftRevision:number;publishedRevision:number|null;documentJson:string;updatedAt:string}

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
  /** Tetiklendiğinde otomatik bakım iş emri oluştur (Phase 5). */
  autoCreateWorkOrder?: boolean;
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
  /** Alarm kaç kez escalate edildi. 0 = henüz escalate edilmedi. */
  escalationCount: number;
  /** Son escalate zamanı; null = henüz escalate edilmedi. */
  escalatedAt: string | null;
  lastOccurrenceTime?: string;
  occurrenceCount?: number;
  shelvedUntil?: string | null;
  shelvedBy?: string | null;
  shelvedReason?: string | null;
  messageSnapshot?: string; unitSnapshot?: string; qualitySnapshot?: number | null;
  assetIdSnapshot?: string | null; semanticRoleSnapshot?: string | null;
}

export interface ScadaAlarmSummary {
  criticalActive: number;
  warningActive: number;
  infoActive: number;
  totalToday: number;
  unacknowledged: number;
}

export type SmtpEncryptionMode =
  | "Auto"
  | "StartTls"
  | "SslOnConnect"
  | "StartTlsWhenAvailable"
  | "None";

export interface SmtpSettingsDto {
  host: string;
  port: number;
  useSsl: boolean;
  /** Auto · StartTls · SslOnConnect · None. */
  encryptionMode: SmtpEncryptionMode;
  /** Kendinden imzalı / güvenilmeyen SSL sertifikalarına izin ver. */
  allowSelfSignedCerts: boolean;
  /** Kimlik doğrulama gerektir (kapalıysa kullanıcı adı/parola atlanır). */
  requireAuth: boolean;
  /** Bağlan/gönder zaman aşımı (saniye). */
  timeoutSeconds: number;
  username: string;
  /** Yalnızca yazma; sunucu asla geri döndürmez. */
  password?: string | null;
  fromEmail: string;
  fromName: string;
  recipients: string;
  enabled: boolean;
  hasPassword: boolean;
  /** Yalnızca /smtp/test için: tekil test hedefi (kalıcı kaydedilmez). */
  testRecipientEmail?: string | null;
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

// ----------------------------------------------------- düzenler

export const getLayouts = (type?: LayoutType) =>
  req<ScadaLayout[]>(
    `/layouts${type ? `?type=${encodeURIComponent(type)}` : ""}`,
  );

export const getLayout = (id: string) =>
  req<ScadaLayout>(`/layouts/${encodeURIComponent(id)}`);

export const getDefaultLayout = (type: LayoutType) =>
  req<ScadaLayout | undefined>(`/layouts/default/${encodeURIComponent(type)}`);

export const saveLayout = (layout: Partial<ScadaLayout>) =>
  req<ScadaLayout>("/layouts", {
    method: "POST",
    body: JSON.stringify(layout),
  });

export const setDefaultLayout = (id: string) =>
  req<void>(`/layouts/${encodeURIComponent(id)}/default`, { method: "POST" });

export const deleteLayout = (id: string) =>
  req<void>(`/layouts/${encodeURIComponent(id)}`, { method: "DELETE" });
export const saveScadaDraft=(id:string,screen:Partial<ScadaScreen>,documentJson:string)=>req<ScadaScreen>(`/scada/screens/${encodeURIComponent(id)}/draft`,{method:"PUT",body:JSON.stringify({...screen,documentJson,summary:"Engineering draft saved"})});
export const validateScada=(id:string)=>req<ScadaValidation>(`/scada/screens/${encodeURIComponent(id)}/validate`,{method:"POST"});
export const publishScada=(id:string,summary="Engineering publication")=>req(`/scada/screens/${encodeURIComponent(id)}/publish`,{method:"POST",body:JSON.stringify({summary})});
export const getScadaRevisions=(id:string)=>req<{revision:number;lifecycle:string;changedBy:string;changedAt:string;changeSummary:string}[]>(`/scada/screens/${encodeURIComponent(id)}/revisions`);
export const getRuntimeLayouts=async(type?:LayoutType):Promise<ScadaLayout[]>=>{const screens=await req<ScadaScreen[]>("/scada/runtime/screens");return Promise.all(screens.filter(s=>!type||s.type===type).sort((a,b)=>a.name.localeCompare(b.name)||a.id.localeCompare(b.id)).map(async(s,i)=>{const r=await req<{documentJson:string;publishedAt?:string}>(`/scada/runtime/screens/${encodeURIComponent(s.id)}`);return{id:s.id,name:s.name,type:s.type,isDefault:i===0,layoutJson:r.documentJson,updatedAt:r.publishedAt??s.updatedAt};}));};
export const getRuntimeSnapshot=(id:string)=>req<ScadaRuntimeSnapshot>(`/scada/runtime/screens/${encodeURIComponent(id)}/snapshot`);
export const getScadaTemplates=(kind:"Symbol"|"Faceplate")=>req<ScadaTemplate[]>(`/scada/${kind==="Symbol"?"symbol":"faceplate"}-templates`);
export const saveScadaTemplate=(template:Partial<ScadaTemplate>)=>req<ScadaTemplate>("/scada/templates",{method:"POST",body:JSON.stringify(template)});
export const publishScadaTemplate=(id:string)=>req(`/scada/templates/${encodeURIComponent(id)}/publish`,{method:"POST"});

// ----------------------------------------------------- alarm kuralları

export const getAlarmRules = () => req<ScadaAlarmRule[]>("/alarms/definitions");

export const saveAlarmRule = (rule: Partial<ScadaAlarmRule>) =>
  req<ScadaAlarmRule>("/alarms/definitions", {
    method: "POST",
    body: JSON.stringify(rule),
  });

export const deleteAlarmRule = (id: string) =>
  req<void>(`/alarms/definitions/${encodeURIComponent(id)}`, { method: "DELETE" });

// ----------------------------------------------------- alarm olayları

export const getActiveAlarms = () =>
  req<ScadaAlarmEvent[]>("/alarms/active");

export const getAlarmHistory = (limit = 200) =>
  req<ScadaAlarmEvent[]>(`/alarms/history?limit=${limit}`);

export const getAlarmSummary = () =>
  req<ScadaAlarmSummary>("/alarms/summary");

export const acknowledgeAlarm = (id: number, acknowledgedBy?: string) =>
  req<ScadaAlarmEvent>(`/alarms/${id}/acknowledge`, {
    method: "POST",
    body: JSON.stringify({ acknowledgedBy }),
  });

export const acknowledgeAllAlarms = (acknowledgedBy?: string) =>
  req<{ acknowledged: number }>("/alarms/acknowledge", {
    method: "POST",
    body: JSON.stringify({ acknowledgedBy }),
  });

/** Bir alarm olayını süreli olarak rafa kaldırır (time-bound suppression). */
export const shelveAlarm = (
  id: number,
  durationMinutes: number,
  reason: string,
  userId = "operator",
) =>
  req<{ id: number; shelvedUntil: string }>(`/alarms/${id}/shelve`, {
    method: "POST",
    body: JSON.stringify({ durationMinutes, reason, userId }),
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

/**
 * Tek bir etiketin altörneklenmiş geçmiş serisi (Tag Detay görünümü trend grafiği).
 * Backend: GET /api/history?tagId=&from=&to=&maxPoints=
 */
export function getTagHistory(
  tagId: string,
  fromIso: string,
  toIso: string,
  maxPoints = 1000,
): Promise<TrendSeries> {
  const params = new URLSearchParams({
    tagId,
    from: fromIso,
    to: toIso,
    maxPoints: String(maxPoints),
  });
  return req<TrendSeries>(`/history?${params.toString()}`);
}

// =====================================================
// Kontrol (yazma) — Select-Before-Operate
// =====================================================

export interface TagWriteResult {
  success: boolean;
  tagId: string;
  oldValue: number | null;
  newValue: number;
  error?: string | null;
  auditLogId: number;
}

export interface TagWriteLog {
  id: number;
  tagId: string;
  nodeId: string;
  oldValue: number | null;
  newValue: number;
  userId: string;
  /** "Success" | "Failed" */
  status: string;
  errorMessage: string | null;
  timestamp: string;
}

/**
 * Etikete kontrol komutu gönderir.
 * SBO onayı ÇAĞIRAN tarafından alınmış olmalıdır (ControlConfirmModal).
 * Sunucu reddederse HTTP 403 döner ve hata fırlatılır.
 */
export async function writeTag(
  tagRowId: number,
  value: number,
): Promise<TagWriteResult> {
  // GÜVENLİK: yazma uç noktası kimlik doğrulaması + SUNUCU TARAFI Select-Before-Operate
  // gerektirir. Önce /select (arm) tek kullanımlık bir belirteç üretir, ardından /write
  // (operate) bu belirteçle çağrılır. Kullanıcı kimliği sunucuda JWT'den alınır.
  const headers: Record<string, string> = { "Content-Type": "application/json" };
  const token = localStorage.getItem(TOKEN_KEY);
  if (token) headers["Authorization"] = `Bearer ${token}`;

  // 1) SBO select (arm)
  const selRes = await fetch(`/api/tags/${tagRowId}/select`, {
    method: "POST",
    headers,
    body: JSON.stringify({ value }),
  });
  handleUnauthorizedResponse(selRes);
  const selText = await selRes.text();
  if (!selRes.ok) {
    const p = selText ? (JSON.parse(selText) as { error?: string }) : null;
    const message =
      selRes.status === 401
        ? "Oturum gerekli: yazma komutu için giriş yapın."
        : selRes.status === 403
          ? p?.error ?? "Yetkisiz veya yazılabilir olmayan etiket."
          : p?.error ?? `Seçim reddedildi (HTTP ${selRes.status})`;
    console.error("SBO select refused:", message);
    throw new Error(message);
  }
  const sel = JSON.parse(selText) as { token: string };

  // 2) SBO operate (write) — belirteçle.
  const res = await fetch(`/api/tags/${tagRowId}/write`, {
    method: "POST",
    headers,
    body: JSON.stringify({ value, token: sel.token }),
  });
  handleUnauthorizedResponse(res);

  const text = await res.text();
  const payload = text ? (JSON.parse(text) as TagWriteResult) : null;

  if (!res.ok) {
    const message =
      res.status === 401
        ? "Oturum gerekli: yazma komutu için giriş yapın."
        : res.status === 403 && !payload?.error
          ? "Yetkisiz: bu komut için Operator rolü gerekli."
          : payload?.error ?? `Yazma reddedildi (HTTP ${res.status})`;
    console.error("Tag write refused:", message);
    throw new Error(message);
  }

  return payload as TagWriteResult;
}

export const getWriteLogs = (tagId?: string, limit = 200) =>
  req<TagWriteLog[]>(
    `/tags/write-logs?limit=${limit}${tagId ? `&tagId=${encodeURIComponent(tagId)}` : ""}`,
  );

// =====================================================
// Hesaplanan etiket ifadeleri
// =====================================================

export interface ExpressionTestResult {
  valid: boolean;
  evaluated: boolean;
  value: number;
  error?: string | null;
  referencedTags: string[];
  missingTags: string[];
  inputs: { tagId: string; value: number }[];
}

export const testExpression = (expression: string) =>
  req<ExpressionTestResult>("/tags/expression/test", {
    method: "POST",
    body: JSON.stringify({ expression }),
  });

export const validateExpression = (expression: string) =>
  req<ExpressionTestResult>("/tags/expression/validate", {
    method: "POST",
    body: JSON.stringify({ expression }),
  });

// =====================================================
// Kiosk / çalışma zamanı profilleri
// =====================================================

export type KioskMode = "single" | "carousel";

export interface KioskConfig {
  id: string;
  name: string;
  mode: KioskMode;
  layoutType: LayoutType;
  layoutIds: string[];
  rotationIntervalSeconds: number;
  isDefault: boolean;
  updatedAt?: string;
}

export const getKioskConfigs = (type?: LayoutType) =>
  req<KioskConfig[]>(
    `/kiosk-configs${type ? `?type=${encodeURIComponent(type)}` : ""}`,
  );

export const getDefaultKioskConfig = (type: LayoutType) =>
  req<KioskConfig | undefined>(
    `/kiosk-configs/default/${encodeURIComponent(type)}`,
  );

export const saveKioskConfig = (config: Partial<KioskConfig>) =>
  req<KioskConfig>("/kiosk-configs", {
    method: "POST",
    body: JSON.stringify(config),
  });

export const deleteKioskConfig = (id: string) =>
  req<void>(`/kiosk-configs/${encodeURIComponent(id)}`, { method: "DELETE" });

// =====================================================
// AI düzen üretimi
// =====================================================

export interface AiWidgetDto {
  id: string;
  type: string;
  title: string;
  x: number;
  y: number;
  w: number;
  h: number;
  z: number;
  color: string;
  tagId: string | null;
  tagIds: string[];
  min: number;
  max: number;
  unit: string;
  decimals: number;
}

export interface AiPageDto {
  name: string;
  widgets: AiWidgetDto[];
}

export interface AiGenerateResponse {
  type: string;
  pages: AiPageDto[];
  /** "deepseek" | "heuristic" | "none" */
  engine: string;
  model?: string | null;
  notice?: string | null;
  tagsConsidered: number;
  widgetsPlaced: number;
  elapsedMs: number;
  savedLayoutIds: string[];
  warnings: string[];
}

export interface AiStatus {
  llmConfigured: boolean;
  /** Yalnızca yapılandırılmışsa model adı; API anahtarı ASLA dönmez. */
  model: string | null;
  engine: string;
  notice?: string | null;
}

export interface AiGenerateRequestDto {
  focusMode: string;
  pageTarget: string;
  persist?: boolean;
  replaceExisting?: boolean;
}

export const getAiStatus = () => req<AiStatus>("/ai/status");

export const generateScadaWithAi = (body: AiGenerateRequestDto) =>
  req<AiGenerateResponse>("/ai/generate-scada", {
    method: "POST",
    body: JSON.stringify(body),
  });

export const generateDashboardWithAi = (body: AiGenerateRequestDto) =>
  req<AiGenerateResponse>("/ai/generate-dashboard", {
    method: "POST",
    body: JSON.stringify(body),
  });
