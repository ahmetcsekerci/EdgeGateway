const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";
const DEFAULT_TIMEOUT_MS = 15_000;

export class ApiError extends Error {
  readonly status: number;
  readonly path: string;
  readonly details?: unknown;

  constructor(status: number, path: string, message: string, details?: unknown) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.path = path;
    this.details = details;
  }
}

export interface ApiRequestOptions extends RequestInit {
  timeoutMs?: number;
  skipAuth?: boolean;
}

export function getAccessToken(): string | null {
  return localStorage.getItem(TOKEN_KEY);
}

export function clearAccessToken(): void {
  localStorage.removeItem(TOKEN_KEY);
}

/** Apply the single application-wide expired-session contract to every API adapter. */
export function handleUnauthorizedResponse(response: Response): void {
  if (response.status !== 401) return;
  clearAccessToken();
  window.dispatchEvent(new CustomEvent("edgegateway:unauthorized"));
}

export async function apiRequest<T>(path: string, options: ApiRequestOptions = {}): Promise<T> {
  const { timeoutMs = DEFAULT_TIMEOUT_MS, skipAuth = false, signal, ...init } = options;
  const timeoutController = new AbortController();
  const timeout = window.setTimeout(() => timeoutController.abort("timeout"), timeoutMs);
  const abort = () => timeoutController.abort(signal?.reason);
  signal?.addEventListener("abort", abort, { once: true });

  try {
    const headers = new Headers(init.headers);
    if (init.body != null && !headers.has("Content-Type")) headers.set("Content-Type", "application/json");
    const token = skipAuth ? null : getAccessToken();
    if (token) headers.set("Authorization", `Bearer ${token}`);

    const response = await fetch(`${BASE}${path}`, { ...init, headers, signal: timeoutController.signal });
    handleUnauthorizedResponse(response);

    const raw = response.status === 204 ? "" : await response.text();
    let body: unknown = undefined;
    if (raw) {
      try { body = JSON.parse(raw); }
      catch { body = raw; }
    }

    if (!response.ok) {
      const serverMessage = typeof body === "object" && body !== null && "error" in body
        ? String((body as { error?: unknown }).error)
        : typeof body === "string" && body.trim() ? body : response.statusText;
      throw new ApiError(response.status, path, serverMessage || `HTTP ${response.status}`, body);
    }

    return body as T;
  } catch (error) {
    if (timeoutController.signal.aborted && !signal?.aborted)
      throw new ApiError(408, path, `Request timed out after ${timeoutMs} ms`);
    throw error;
  } finally {
    window.clearTimeout(timeout);
    signal?.removeEventListener("abort", abort);
  }
}

export const queryKeys = {
  notifications: (limit = 30) => ["notifications", { limit }] as const,
  unreadNotifications: () => ["notifications", "unread-count"] as const,
  tagSeries: (tagId: string, limit: number) => ["tag-series", tagId, limit] as const,
  gatewayStatus: () => ["gateway-status"] as const,
};
