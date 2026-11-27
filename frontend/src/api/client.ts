// =====================================================
// EdgeGateway — API Client (fetch wrapper)
// =====================================================

import type {
  GatewayStatus,
  TagDefinition,
  TagSnapshot,
  DataPoint,
  PurgeConfig,
  RuntimeConfig,
  AlarmRule,
  AlarmInstance,
  AlarmSummary,
  OeeSnapshot,
  EnergySnapshot,
  DashboardSummary,
  LoginRequest,
  LoginResponse,
  BackupInfo,
  BackupResult,
  RetentionConfig,
  DiscoveryRequest,
  DiscoveryResponse,
  DiscoveryProgress,
  ImportResult,
  DiagnosticsSnapshot,
  GenerateReportRequest,
  OeeDashboardResponse,
  ReportArtifactDownload,
  ReportFormat,
  ReportGenerationLog,
  ReportSchedule,
  ReportScheduleInput,
} from "./types";
import type { ScadaAlarmEvent } from "./scada";

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

// ---- Token Management ----

function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY);
}

function saveToken(token: string): void {
  localStorage.setItem(TOKEN_KEY, token);
}

function clearToken(): void {
  localStorage.removeItem(TOKEN_KEY);
}

export function setLogoutCallback(cb: () => void) {
  logoutCallback = cb;
}

let logoutCallback: (() => void) | null = null;

export function logout() {
  clearToken();
  if (logoutCallback) logoutCallback();
}

export function isAuthenticated(): boolean {
  return !!getToken();
}

// ---- Core Request ----

interface RequestBehavior {
  unauthorized?: "expire-session" | "reject";
}

export async function request<T>(
  path: string,
  init?: RequestInit,
  behavior: RequestBehavior = {},
): Promise<T> {
  const url = `${BASE}${path}`;
  const token = getToken();

  const headers: Record<string, string> = {
    "Content-Type": "application/json",
    ...(init?.headers as Record<string, string> | undefined),
  };

  if (token) {
    headers["Authorization"] = `Bearer ${token}`;
  }

  const res = await fetch(url, {
    ...init,
    headers,
  });

  if (res.status === 401 && behavior.unauthorized !== "reject") {
    clearToken();
    if (logoutCallback) logoutCallback();
    throw new Error("Session expired. Please login again.");
  }

  if (!res.ok) {
    const text = await res.text().catch(() => "Unknown error");
    const rejectedCredentials = res.status === 401 && behavior.unauthorized === "reject";
    const message = rejectedCredentials
      ? "Invalid username or password."
      : `API ${res.status} (${path}): ${text}`;
    // Ağ/sunucu hatalarını her zaman konsola yaz — sessiz başarısızlık
    // hata ayıklamayı imkânsız kılıyordu.
    if (!rejectedCredentials) console.error(message);
    throw new Error(message);
  }

  // 204 No Content ve boş gövdeli yanıtlarda res.json() patlar.
  if (res.status === 204) {
    return undefined as T;
  }

  const text = await res.text();
  if (!text) {
    return undefined as T;
  }

  try {
    return JSON.parse(text) as T;
  } catch (err) {
    console.error(`API ${path}: geçersiz JSON yanıtı`, text, err);
    throw new Error(`Invalid JSON response from ${path}`);
  }
}

// =====================================================
// Monitoring
// =====================================================
export async function getGatewayStatus(): Promise<GatewayStatus> {
  return request<GatewayStatus>("/monitoring/status");
}

export async function getTagSnapshots(signal?: AbortSignal): Promise<TagSnapshot[]> {
  return request<TagSnapshot[]>("/monitoring/snapshots", { signal });
}

export async function getTagSeries(
  tagId: string,
  limit = 1000,
): Promise<DataPoint[]> {
  return request<DataPoint[]>(
    `/monitoring/series/${encodeURIComponent(tagId)}?limit=${limit}`,
  );
}

// =====================================================
// Tags CRUD
// Backend: GET/POST /api/tags, PUT/DELETE /api/tags/{id:long}
// =====================================================
export async function getTags(): Promise<TagDefinition[]> {
  return request<TagDefinition[]>("/tags");
}

export async function getTag(id: number): Promise<TagDefinition> {
  return request<TagDefinition>(`/tags/${id}`);
}

/** Yeni etiket oluşturur (POST). Var olanı güncellemek için updateTag kullanın. */
export async function createTag(tag: TagDefinition): Promise<TagDefinition> {
  return request<TagDefinition>("/tags", {
    method: "POST",
    body: JSON.stringify(tag),
  });
}

/** Mevcut etiketi veritabanı satır kimliğiyle günceller. */
export async function updateTag(
  id: number,
  tag: TagDefinition,
): Promise<TagDefinition> {
  return request<TagDefinition>(`/tags/${id}`, {
    method: "PUT",
    body: JSON.stringify(tag),
  });
}

/** Etiketi veritabanı satır kimliğiyle siler (tagId ile değil). */
export async function deleteTag(id: number): Promise<void> {
  await request<void>(`/tags/${id}`, {
    method: "DELETE",
  });
}

/** Birden fazla etiketi tek istekte siler (POST /api/tags/bulk-delete). */
export async function bulkDeleteTags(
  ids: number[],
): Promise<{ deleted: number; requested: number }> {
  return request<{ deleted: number; requested: number }>("/tags/bulk-delete", {
    method: "POST",
    body: JSON.stringify({ ids }),
  });
}

/**
 * Seçili etiketlere ortak alan değişikliği uygular (POST /api/tags/bulk-update):
 * etkinleştir/pasifleştir (enabled) ve/veya adaptör/cihaz yeniden atama.
 * Yalnızca verilen alanlar gönderilir.
 */
export async function bulkUpdateTags(
  ids: number[],
  changes: { enabled?: boolean; adapterInstance?: string },
): Promise<{ updated: number; requested: number }> {
  return request<{ updated: number; requested: number }>("/tags/bulk-update", {
    method: "POST",
    body: JSON.stringify({ ids, ...changes }),
  });
}

// =====================================================
// Configuration
// =====================================================
export async function getRuntimeConfig(): Promise<RuntimeConfig> {
  return request<RuntimeConfig>("/config");
}

export async function updateRuntimeConfig(
  config: RuntimeConfig,
): Promise<RuntimeConfig> {
  return request<RuntimeConfig>("/config", {
    method: "PUT",
    body: JSON.stringify(config),
  });
}

// =====================================================
// Purge
// =====================================================
export async function getPurgeOptions(): Promise<PurgeConfig> {
  return request<PurgeConfig>("/config/purge");
}

export async function updatePurgeOptions(
  opts: PurgeConfig,
): Promise<PurgeConfig> {
  return request<PurgeConfig>("/config/purge", {
    method: "PUT",
    body: JSON.stringify(opts),
  });
}

// =====================================================
// Deadband
// =====================================================
export async function setGlobalDeadband(
  deadband: number,
): Promise<{ deadband: number }> {
  return request("/config/deadband", {
    method: "PUT",
    body: JSON.stringify({ deadband }),
  });
}

// =====================================================
// Alarm Rules CRUD
// =====================================================
export async function getAlarmRules(): Promise<AlarmRule[]> {
  return request<AlarmRule[]>("/alarms/rules");
}

export async function getAlarmRule(id: string): Promise<AlarmRule> {
  return request<AlarmRule>(`/alarms/rules/${encodeURIComponent(id)}`);
}

export async function createAlarmRule(rule: AlarmRule): Promise<AlarmRule> {
  return request<AlarmRule>("/alarms/rules", {
    method: "POST",
    body: JSON.stringify(rule),
  });
}

export async function updateAlarmRule(
  id: number,
  rule: AlarmRule,
): Promise<AlarmRule> {
  return request<AlarmRule>(`/alarms/rules/${id}`, {
    method: "PUT",
    body: JSON.stringify(rule),
  });
}

export async function deleteAlarmRule(id: number): Promise<void> {
  await request<void>(`/alarms/rules/${id}`, {
    method: "DELETE",
  });
}

// =====================================================
// Alarm Instances
// =====================================================
export async function getActiveAlarms(): Promise<AlarmInstance[]> {
  return request<AlarmInstance[]>("/alarms/active");
}

export async function getAlarmHistory(
  limit: number = 100,
): Promise<AlarmInstance[]> {
  return request<AlarmInstance[]>(
    `/alarms/history?limit=${encodeURIComponent(limit)}`,
  );
}

/** Birden fazla alarmı onaylar ve güncel aktif alarm listesini döndürür. */
export async function acknowledgeAlarms(
  alarmIds: number[],
  acknowledgedBy?: string,
): Promise<AlarmInstance[]> {
  return request<AlarmInstance[]>("/alarms/acknowledge", {
    method: "POST",
    body: JSON.stringify({ alarmIds, acknowledgedBy }),
  });
}

export async function getAlarmSummary(): Promise<AlarmSummary> {
  return request<AlarmSummary>("/alarms/summary");
}

// =====================================================
// Executive Dashboard KPIs
// =====================================================
export async function getOeeSnapshot(): Promise<OeeSnapshot> {
  return request<OeeSnapshot>("/kpi/oee");
}

export async function getEnergySnapshot(): Promise<EnergySnapshot> {
  return request<EnergySnapshot>("/kpi/energy");
}

// =====================================================
// Auth (login)
// =====================================================
export interface DemoCredentials {
  username: string;
  password: string;
}

export async function getDemoCredentials(signal?: AbortSignal): Promise<DemoCredentials | undefined> {
  return request<DemoCredentials | undefined>("/auth/demo-credentials", {
    signal,
    cache: "no-store",
  });
}

export async function login(body: LoginRequest): Promise<LoginResponse> {
  const response = await request<LoginResponse>("/auth/login", {
    method: "POST",
    body: JSON.stringify(body),
  }, { unauthorized: "reject" });
  saveToken(response.token);
  return response;
}

// =====================================================
// Private Dashboard (JWT-protected)
// =====================================================
export async function getDashboardSummary(): Promise<DashboardSummary> {
  return request<DashboardSummary>("/private/dashboard/summary");
}

export async function getPrivateOeeSnapshot(): Promise<OeeSnapshot> {
  return request<OeeSnapshot>("/private/dashboard/kpi/oee");
}

export async function getPrivateEnergySnapshot(): Promise<EnergySnapshot> {
  return request<EnergySnapshot>("/private/dashboard/kpi/energy");
}

export async function getPrivateActiveAlarms(): Promise<ScadaAlarmEvent[]> {
  return request<ScadaAlarmEvent[]>("/private/dashboard/alarms/active");
}

export async function getPrivateAlarmSummary(): Promise<AlarmSummary> {
  return request<AlarmSummary>("/private/dashboard/alarms/summary");
}

// =====================================================
// Backup & Restore
// Backend: /api/admin/* — JwtAuthMiddleware tarafından korunur,
// bu çağrılar geçerli bir Bearer token gerektirir (önce login()).
// =====================================================
export async function getBackups(): Promise<BackupInfo[]> {
  return request<BackupInfo[]>("/admin/backups");
}

export async function createBackup(): Promise<BackupResult> {
  return request<BackupResult>("/admin/backup", { method: "POST" });
}

export async function restoreBackup(fileName: string): Promise<void> {
  await request<void>("/admin/restore", {
    method: "POST",
    body: JSON.stringify({ fileName }),
  });
}

// =====================================================
// Retention Settings
// =====================================================
export async function updateRetentionSettings(
  config: RetentionConfig,
): Promise<RetentionConfig> {
  return request<RetentionConfig>("/config/retention", {
    method: "PUT",
    body: JSON.stringify(config),
  });
}

// =====================================================
// Tag Discovery
// =====================================================
export async function discoverTags(
  body: DiscoveryRequest,
): Promise<DiscoveryResponse> {
  return request<DiscoveryResponse>("/tags/discover", {
    method: "POST",
    body: JSON.stringify(body),
  });
}

export async function getDiscoveryProgress(): Promise<DiscoveryProgress> {
  return request<DiscoveryProgress>("/tags/discover/progress");
}

export async function importDiscoveredTags(
  adapterInstanceId: string,
  tags: TagDefinition[],
): Promise<ImportResult> {
  return request<ImportResult>("/tags/discover/import", {
    method: "POST",
    body: JSON.stringify({ adapterInstanceId, tags }),
  });
}

// =====================================================
// Phase 3 — Scheduled reports
// =====================================================

export async function getReportSchedules(): Promise<ReportSchedule[]> {
  return request<ReportSchedule[]>("/reports/schedules");
}

export async function createReportSchedule(
  schedule: ReportScheduleInput,
): Promise<ReportSchedule> {
  return request<ReportSchedule>("/reports/schedules", {
    method: "POST",
    body: JSON.stringify(schedule),
  });
}

export async function updateReportSchedule(
  id: string,
  schedule: ReportScheduleInput,
): Promise<ReportSchedule> {
  return request<ReportSchedule>(`/reports/schedules/${encodeURIComponent(id)}`, {
    method: "PUT",
    body: JSON.stringify(schedule),
  });
}

export async function deleteReportSchedule(id: string): Promise<void> {
  await request<void>(`/reports/schedules/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
}

export async function getReportLogs(limit = 100): Promise<ReportGenerationLog[]> {
  return request<ReportGenerationLog[]>(
    `/reports/logs?limit=${encodeURIComponent(limit)}`,
  );
}

export async function generateReport(
  body: GenerateReportRequest,
): Promise<ReportGenerationLog> {
  return request<ReportGenerationLog>("/reports/generate", {
    method: "POST",
    body: JSON.stringify(body),
  });
}

function contentDispositionFileName(value: string | null): string | null {
  if (!value) return null;
  const utf8 = value.match(/filename\*=UTF-8''([^;]+)/i)?.[1];
  if (utf8) {
    try {
      return decodeURIComponent(utf8.replace(/^"|"$/g, ""));
    } catch {
      return utf8.replace(/^"|"$/g, "");
    }
  }
  return value.match(/filename="?([^";]+)"?/i)?.[1] ?? null;
}

/**
 * Fetches a report artifact with the JWT in the Authorization header. The token
 * never appears in a URL, DOM attribute, browser history entry, or log message.
 */
export async function downloadReportArtifact(
  logId: string,
  format: ReportFormat,
): Promise<ReportArtifactDownload> {
  const path = `/reports/logs/${encodeURIComponent(logId)}/download/${encodeURIComponent(format)}`;
  const token = getToken();
  const res = await fetch(`${BASE}${path}`, {
    headers: token ? { Authorization: `Bearer ${token}` } : undefined,
  });

  if (res.status === 401) {
    clearToken();
    if (logoutCallback) logoutCallback();
    throw new Error("Session expired. Please login again.");
  }
  if (!res.ok) {
    const detail = await res.text().catch(() => "Unable to download artifact");
    throw new Error(`Download failed (${res.status}): ${detail}`);
  }

  const extension = format === "Pdf" ? "pdf" : "xlsx";
  return {
    blob: await res.blob(),
    fileName:
      contentDispositionFileName(res.headers.get("Content-Disposition")) ??
      `report-${logId}.${extension}`,
  };
}

// =====================================================
// Phase 3 — OEE dashboard
// =====================================================

export async function getOeeDashboard(
  windowHours = 24,
  shiftHours = 8,
): Promise<OeeDashboardResponse> {
  return request<OeeDashboardResponse>(
    `/oee/dashboard?windowHours=${encodeURIComponent(windowHours)}&shiftHours=${encodeURIComponent(shiftHours)}`,
  );
}

export async function getDiagnostics(): Promise<DiagnosticsSnapshot> {
  return request<DiagnosticsSnapshot>("/diagnostics");
}

export async function download(path: string, fileName: string): Promise<void> {
  const token = getToken();
  const response = await fetch(`${BASE}${path}`, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
  if (response.status === 401) {
    clearToken();
    if (logoutCallback) logoutCallback();
    throw new Error("Session expired. Please login again.");
  }
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const anchor = document.createElement("a"); anchor.href = url; anchor.download = fileName; anchor.click();
  URL.revokeObjectURL(url);
}
