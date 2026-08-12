// =====================================================
// EdgeGateway — In-app notifications (/api/notifications)
// Per-user; requires a valid Bearer token (any role).
// =====================================================

import { apiRequest } from "./httpClient";

export interface AppNotification {
  id: string;
  userId: string;
  title: string;
  message: string;
  type: string; // approval | assignment | alarm | info
  isAcknowledged: boolean;
  createdAt: string;
}

export const getNotifications = () =>
  apiRequest<AppNotification[]>("/notifications?limit=30");

export const getUnreadCount = () =>
  apiRequest<{ count: number }>("/notifications/unread-count");

export const acknowledgeNotification = (id: string) =>
  apiRequest<{ message: string }>(`/notifications/${encodeURIComponent(id)}/ack`, {
    method: "POST",
  });

export const acknowledgeAllNotifications = () =>
  apiRequest<{ count: number }>("/notifications/ack-all", { method: "POST" });
