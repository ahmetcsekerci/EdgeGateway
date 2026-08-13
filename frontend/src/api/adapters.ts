import { handleUnauthorizedResponse } from "./httpClient";
// =====================================================
// EdgeGateway — Adapter provisioning & diagnostics (/api/adapters)
// =====================================================

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

export interface AdapterTestRequest { protocol: string; host: string; port: number; }
export interface AdapterTestResult { success: boolean; message: string; latencyMs: number; }
export interface AdapterApplyResult { applied: number; message: string; }
export interface AdapterReconnectResult { instance: string; health: string; }

export interface AdapterInstanceRecord {
  id: string;
  name: string;
  protocol: string;
  host: string;
  port: number;
  slaveId: number;
  pollingIntervalMs: number;
  enabled: boolean;
  securityPolicy: string;
  authMode: string;
  topicFilter: string;
  createdAt?: string;
}

export interface AdapterInstanceStatus {
  instance: AdapterInstanceRecord;
  health: string;
  subscribedTags: number;
  successfulReadCount: number;
  failedReadCount: number;
  lastSuccessfulRead: string | null;
}

export interface CommissioningCheck {
  id: string;
  label: string;
  passed: boolean;
  detail: string;
}

export interface CommissioningReport {
  instanceId: string;
  generatedAt: string;
  ready: boolean;
  scorePercent: number;
  boundTagCount: number;
  freshTagCount: number;
  lastSuccessfulRead: string | null;
  checks: CommissioningCheck[];
}

/** Protocol-neutral diagnostic semantics returned by GET /api/adapters/diagnostics. */
export interface AdapterDiagnosticsSnapshot {
  instanceId: string;
  protocol: string;
  health: "Stopped" | "Healthy" | "Degraded" | "Faulted" | string;
  subscribedTags: number;
  successfulReads: number;
  failedReads: number;
  totalReads: number;
  successRatePercent: number;
  lastSuccessfulRead: string | null;
  isStale: boolean;
  staleForSeconds: number | null;
  quality: "Good" | "Uncertain" | "Bad" | string;
  qualityReason:
    | "None"
    | "Stale"
    | "CommunicationFailure"
    | "ConfigurationError"
    | "DeviceFault"
    | string;
}

export const ADAPTER_PROTOCOLS = [
  { value: "ModbusTcp", label: "Modbus TCP Device" },
  { value: "ModbusRtu", label: "Modbus RTU (Serial / RS-485)" },
  { value: "OpcUa", label: "OPC UA PLC" },
  { value: "Mqtt", label: "MQTT Broker" },
  { value: "SparkplugB", label: "MQTT Sparkplug B" },
] as const;

export interface DeviceDiscoveryRequest {
  protocol: string;
  startIp: string;
  endIp?: string;
  port: number;
  slaveIdStart?: number;
  slaveIdEnd?: number;
  timeoutMs?: number;
}

export interface DiscoveredDevice {
  ip: string;
  port: number;
  slaveId: number;
  protocol: string;
  serverName: string;
  responseTimeMs: number;
}
export interface DeviceDiscoveryResult {
  devices: DiscoveredDevice[];
  scannedHosts: number;
  durationMs: number;
  error?: string | null;
}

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
    throw new Error(text || `API ${res.status} (${path})`);
  }
  if (res.status === 204) return undefined as T;
  const body = await res.text();
  return body ? (JSON.parse(body) as T) : (undefined as T);
}

export const testAdapterConnection = (payload: AdapterTestRequest) =>
  req<AdapterTestResult>("/adapters/test", { method: "POST", body: JSON.stringify(payload) });
export const applyAdapterConfig = () => req<AdapterApplyResult>("/adapters/apply", { method: "POST" });
export const reconnectAdapter = (instance: string) =>
  req<AdapterReconnectResult>(`/adapters/${encodeURIComponent(instance)}/reconnect`, { method: "POST" });
export const listAdapters = () => req<AdapterInstanceStatus[]>("/adapters");
export const getAdapterDiagnostics = () => req<AdapterDiagnosticsSnapshot[]>("/adapters/diagnostics");
export const getAdapterCommissioning = (instance: string) =>
  req<CommissioningReport>(`/adapters/${encodeURIComponent(instance)}/commissioning`);
export const createAdapter = (record: Partial<AdapterInstanceRecord>) =>
  req<AdapterInstanceRecord>("/adapters", { method: "POST", body: JSON.stringify(record) });
export const updateAdapter = (id: string, record: Partial<AdapterInstanceRecord>) =>
  req<AdapterInstanceRecord>(`/adapters/${encodeURIComponent(id)}`, { method: "PUT", body: JSON.stringify(record) });
export const deleteAdapter = (id: string) =>
  req<void>(`/adapters/${encodeURIComponent(id)}`, { method: "DELETE" });
export const discoverDevices = (payload: DeviceDiscoveryRequest) =>
  req<DeviceDiscoveryResult>("/adapters/discover-devices", { method: "POST", body: JSON.stringify(payload) });
