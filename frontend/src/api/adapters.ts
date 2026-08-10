// =====================================================
// EdgeGateway — Adapter provisioning & diagnostics (/api/adapters)
// Requires a valid Bearer token; backend gates these at Supervisor+.
// =====================================================

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

/** POST /api/adapters/test payload — a raw TCP reachability probe. */
export interface AdapterTestRequest {
  protocol: string;
  host: string;
  port: number;
}

/** Result of a connection probe (Success/Failure drives the toast). */
export interface AdapterTestResult {
  success: boolean;
  message: string;
  latencyMs: number;
}

/** Result of "Save & Apply" — how many running adapters were re-provisioned. */
export interface AdapterApplyResult {
  applied: number;
  message: string;
}

/** Result of a single-adapter force reconnect. */
export interface AdapterReconnectResult {
  instance: string;
  health: string;
}

/** A persisted adapter instance (device/connection) — C# AdapterInstanceRecord. */
export interface AdapterInstanceRecord {
  id: string;
  name: string;
  protocol: string; // "ModbusTcp" | "OpcUa" | "Mqtt"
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

/** Adapter instance + live health — C# AdapterInstanceStatus (GET /api/adapters). */
export interface AdapterInstanceStatus {
  instance: AdapterInstanceRecord;
  health: string; // Healthy | Degraded | Faulted | Stopped
  subscribedTags: number;
  successfulReadCount: number;
  failedReadCount: number;
  lastSuccessfulRead: string | null;
}

export const ADAPTER_PROTOCOLS = [
  { value: "ModbusTcp", label: "Modbus TCP Device" },
  { value: "ModbusRtu", label: "Modbus RTU (Serial / RS-485)" },
  { value: "OpcUa", label: "OPC UA PLC" },
  { value: "Mqtt", label: "MQTT Broker" },
  { value: "SparkplugB", label: "MQTT Sparkplug B" },
] as const;

/** POST /api/adapters/discover-devices request. */
export interface DeviceDiscoveryRequest {
  protocol: string;
  startIp: string;
  endIp?: string;
  port: number;
  slaveIdStart?: number;
  slaveIdEnd?: number;
  timeoutMs?: number;
}

/** A device found by the network scanner. */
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
  if (!res.ok) {
    const text = await res.text().catch(() => "");
    throw new Error(text || `API ${res.status} (${path})`);
  }
  if (res.status === 204) return undefined as T;
  const body = await res.text();
  return body ? (JSON.parse(body) as T) : (undefined as T);
}

/** Fire a real TCP probe against host:port and return Success/Failure. */
export const testAdapterConnection = (payload: AdapterTestRequest) =>
  req<AdapterTestResult>("/adapters/test", {
    method: "POST",
    body: JSON.stringify(payload),
  });

/** Push the persisted RuntimeConfig into the running adapters (reconnect in place). */
export const applyAdapterConfig = () =>
  req<AdapterApplyResult>("/adapters/apply", { method: "POST" });

/** Force a single adapter instance to tear down and re-establish its socket. */
export const reconnectAdapter = (instance: string) =>
  req<AdapterReconnectResult>(
    `/adapters/${encodeURIComponent(instance)}/reconnect`,
    { method: "POST" },
  );

// ----------------------------------------------------- multi-instance CRUD

/** List all configured adapter instances (devices) with live health. */
export const listAdapters = () =>
  req<AdapterInstanceStatus[]>("/adapters");

/** Create a new device / adapter instance. */
export const createAdapter = (record: Partial<AdapterInstanceRecord>) =>
  req<AdapterInstanceRecord>("/adapters", {
    method: "POST",
    body: JSON.stringify(record),
  });

/** Update an existing adapter instance's IP/Port/settings. */
export const updateAdapter = (id: string, record: Partial<AdapterInstanceRecord>) =>
  req<AdapterInstanceRecord>(`/adapters/${encodeURIComponent(id)}`, {
    method: "PUT",
    body: JSON.stringify(record),
  });

/** Delete an adapter instance (connection). */
export const deleteAdapter = (id: string) =>
  req<void>(`/adapters/${encodeURIComponent(id)}`, { method: "DELETE" });

/** Scan an IP range for online devices of the given protocol. */
export const discoverDevices = (payload: DeviceDiscoveryRequest) =>
  req<DeviceDiscoveryResult>("/adapters/discover-devices", {
    method: "POST",
    body: JSON.stringify(payload),
  });
