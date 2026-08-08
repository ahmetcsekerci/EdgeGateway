// =====================================================
// EdgeGateway — In-app notifications (/api/notifications)
// Per-user; requires a valid Bearer token (any role).
// =====================================================

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

export interface AppNotification {
  id: string;
  userId: string;
  title: string;
  message: string;
  type: string; // approval | assignment | alarm | info
  isAcknowledged: boolean;
  createdAt: string;
}

async function req<T>(path: string, init?: RequestInit): Promise<T> {
  const headers: Record<string, string> = {
    "Content-Type": "application/json",
    ...(init?.headers as Record<string, string> | undefined),
  };
  const token = localStorage.getItem(TOKEN_KEY);
  if (token) headers["Authorization"] = `Bearer ${token}`;

  const res = await fetch(`${BASE}${path}`, { headers, ...init });
  if (!res.ok) throw new Error(`API ${res.status} (${path})`);
  if (res.status === 204) return undefined as T;
  const body = await res.text();
  return body ? (JSON.parse(body) as T) : (undefined as T);
}

export const getNotifications = () =>
  req<AppNotification[]>("/notifications?limit=30");

export const getUnreadCount = () =>
  req<{ count: number }>("/notifications/unread-count");

export const acknowledgeNotification = (id: string) =>
  req<{ message: string }>(`/notifications/${encodeURIComponent(id)}/ack`, {
    method: "POST",
  });

export const acknowledgeAllNotifications = () =>
  req<{ count: number }>("/notifications/ack-all", { method: "POST" });
