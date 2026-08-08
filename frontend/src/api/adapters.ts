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
