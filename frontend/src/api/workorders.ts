import { handleUnauthorizedResponse } from "./httpClient";
// =====================================================
// EdgeGateway — Work Order / Maintenance API (/api/workorders)
// Requires a valid Bearer token (Operator+; DELETE needs Supervisor+).
// =====================================================

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

export type WorkOrderStatus =
  | "Open"
  | "InProgress"
  | "PendingApproval"
  | "Resolved"
  | "Closed";
export type WorkOrderPriority = "Low" | "Medium" | "High" | "Critical";

export const WORK_ORDER_STATUSES: WorkOrderStatus[] = [
  "Open",
  "InProgress",
  "PendingApproval",
  "Resolved",
  "Closed",
];
export const WORK_ORDER_PRIORITIES: WorkOrderPriority[] = [
  "Low",
  "Medium",
  "High",
  "Critical",
];

export interface WorkOrder {
  id: string;
  title: string;
  description: string;
  priority: WorkOrderPriority;
  status: WorkOrderStatus;
  assignedToUserId: string | null;
  triggeredByAlarmId: string | null;
  resolutionNotes: string | null;
  dueDate: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface Assignee {
  username: string;
  fullName: string;
}

export interface WorkOrderHistory {
  id: string;
  workOrderId: string;
  actorUserId: string;
  actorName: string;
  action: string;
  fromStatus: string | null;
  toStatus: string | null;
  comments: string | null;
  createdAt: string;
}

export interface ApprovalSettings {
  enabled: boolean;
  structure: string;
  approvalRoles: string[];
}

/** SignalR "WorkOrderChanged" real-time event — broadcast to all sessions. */
export interface WorkOrderChangeEvent {
  id: string;
  status: WorkOrderStatus;
  title: string;
  priority: WorkOrderPriority;
  assignedToUserId: string | null;
  /** created | updated | approval-requested | approved | rejected | deleted */
  action: string;
  actorName: string;
}

export interface CreateWorkOrder {
  title: string;
  description?: string;
  priority: WorkOrderPriority;
  assignedToUserId?: string | null;
  dueDate?: string | null;
}

export interface UpdateWorkOrder {
  title?: string;
  description?: string;
  priority?: WorkOrderPriority;
  status?: WorkOrderStatus;
  assignedToUserId?: string | null;
  resolutionNotes?: string | null;
  dueDate?: string | null;
}

/** Convert a date-only field to a stable local-calendar due instant. */
export function dueDateToIso(value: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return null;
  const [, year, month, day] = match;
  const date = new Date(Date.UTC(Number(year), Number(month) - 1, Number(day), 12));
  if (
    date.getUTCFullYear() !== Number(year) ||
    date.getUTCMonth() !== Number(month) - 1 ||
    date.getUTCDate() !== Number(day)
  ) {
    return null;
  }
  return date.toISOString();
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
    let message = `API ${res.status}`;
    try {
      const parsed = JSON.parse(text) as { error?: string };
      if (parsed?.error) message = parsed.error;
    } catch {
      if (text) message = text;
    }
    throw new Error(message);
  }
  if (res.status === 204) return undefined as T;
  const body = await res.text();
  return body ? (JSON.parse(body) as T) : (undefined as T);
}

export function getWorkOrders(filters?: {
  status?: string;
  priority?: string;
  assignedTo?: string;
}): Promise<WorkOrder[]> {
  const params = new URLSearchParams();
  if (filters?.status) params.set("status", filters.status);
  if (filters?.priority) params.set("priority", filters.priority);
  if (filters?.assignedTo) params.set("assignedTo", filters.assignedTo);
  const q = params.toString();
  return req<WorkOrder[]>(`/workorders${q ? `?${q}` : ""}`);
}

export const getAssignees = () => req<Assignee[]>("/workorders/assignees");

export const createWorkOrder = (body: CreateWorkOrder) =>
  req<WorkOrder>("/workorders", { method: "POST", body: JSON.stringify(body) });

export const updateWorkOrder = (id: string, body: UpdateWorkOrder) =>
  req<WorkOrder>(`/workorders/${encodeURIComponent(id)}`, {
    method: "PUT",
    body: JSON.stringify(body),
  });

export const deleteWorkOrder = (id: string) =>
  req<void>(`/workorders/${encodeURIComponent(id)}`, { method: "DELETE" });

export const getWorkOrderHistory = (id: string) =>
  req<WorkOrderHistory[]>(`/workorders/${encodeURIComponent(id)}/history`);

export const getApprovalSettings = () =>
  req<ApprovalSettings>("/workorders/approval-settings");

export const approveWorkOrder = (id: string, notes?: string) =>
  req<WorkOrder>(`/workorders/${encodeURIComponent(id)}/approve`, {
    method: "POST",
    body: JSON.stringify({ notes: notes ?? "" }),
  });

export const rejectWorkOrder = (id: string, notes?: string) =>
  req<WorkOrder>(`/workorders/${encodeURIComponent(id)}/reject`, {
    method: "POST",
    body: JSON.stringify({ notes: notes ?? "" }),
  });
