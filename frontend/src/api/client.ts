// =====================================================
// EdgeGateway — API Client (fetch wrapper)
// =====================================================

import type {
  GatewayStatus,
  TagDefinition,
  TagSnapshot,
  PurgeOptions,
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
} from "./types";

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

async function request<T>(path: string, init?: RequestInit): Promise<T> {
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
    headers,
    ...init,
  });

  if (res.status === 401) {
    clearToken();
    if (logoutCallback) logoutCallback();
    throw new Error("Session expired. Please login again.");
  }

  if (!res.ok) {
    const text = await res.text().catch(() => "Unknown error");
    throw new Error(`API ${res.status} (${path}): ${text}`);
  }
  return res.json() as Promise<T>;
}

// =====================================================
// Monitoring
// =====================================================
export async function getGatewayStatus(): Promise<GatewayStatus> {
  return request<GatewayStatus>("/monitoring/status");
}

export async function getTagSnapshots(): Promise<TagSnapshot[]> {
  return request<TagSnapshot[]>("/monitoring/snapshots");
}

// =====================================================
// Tags CRUD
// =====================================================
export async function getTags(): Promise<TagDefinition[]> {
  return request<TagDefinition[]>("/tags");
}

export async function getTag(tagId: string): Promise<TagDefinition> {
  return request<TagDefinition>(`/tags/${encodeURIComponent(tagId)}`);
}

export async function createTag(tag: TagDefinition): Promise<TagDefinition> {
  return request<TagDefinition>("/tags", {
    method: "PUT",
    body: JSON.stringify(tag),
  });
}

export async function deleteTag(tagId: string): Promise<void> {
  await request<void>(`/tags/${encodeURIComponent(tagId)}`, {
    method: "DELETE",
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
export async function getPurgeOptions(): Promise<PurgeOptions> {
  return request<PurgeOptions>("/config/purge");
}

export async function updatePurgeOptions(
  opts: PurgeOptions,
): Promise<PurgeOptions> {
  return request<PurgeOptions>("/config/purge", {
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
    method: "PUT",
    body: JSON.stringify(rule),
  });
}

export async function deleteAlarmRule(id: string): Promise<void> {
  await request<void>(`/alarms/rules/${encodeURIComponent(id)}`, {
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

export async function acknowledgeAlarms(
  alarmIds: string[],
): Promise<AlarmInstance[]> {
  return request<AlarmInstance[]>("/alarms/acknowledge", {
    method: "POST",
    body: JSON.stringify({ alarmIds }),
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
export async function login(body: LoginRequest): Promise<LoginResponse> {
  const response = await request<LoginResponse>("/auth/login", {
    method: "POST",
    body: JSON.stringify(body),
  });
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

export async function getPrivateActiveAlarms(): Promise<AlarmInstance[]> {
  return request<AlarmInstance[]>("/private/dashboard/alarms/active");
}

export async function getPrivateAlarmSummary(): Promise<AlarmSummary> {
  return request<AlarmSummary>("/private/dashboard/alarms/summary");
}

// =====================================================
// Backup & Restore
// =====================================================
export async function getBackups(): Promise<BackupInfo[]> {
  return request<BackupInfo[]>("/backups");
}

export async function createBackup(): Promise<BackupResult> {
  return request<BackupResult>("/backups", { method: "POST" });
}

export async function restoreBackup(fileName: string): Promise<void> {
  await request<void>("/backups/restore", {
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
  tags: TagDefinition[],
): Promise<{ imported: number }> {
  return request<{ imported: number }>("/tags/discover/import", {
    method: "POST",
    body: JSON.stringify({ tags }),
  });
}
