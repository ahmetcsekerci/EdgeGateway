import { handleUnauthorizedResponse } from "./httpClient";
// =====================================================
// EdgeGateway — User administration API (/api/admin/users)
// Requires a valid Bearer token; GET needs Supervisor+, mutations need Admin.
// =====================================================

import type { RbacRole } from "@/auth/AuthContext";

const BASE = "/api";
const TOKEN_KEY = "edgegateway_token";

export interface UserDto {
  id: number;
  username: string;
  fullName: string;
  role: RbacRole;
  enabled: boolean;
  email: string;
  phone: string | null;
  managerId: number | null;
  receiveAlarmEmails: boolean;
  lastLogin: string | null;
  createdAt: string;
}

export interface CreateUserRequest {
  username: string;
  password: string;
  fullName: string;
  role: RbacRole;
  email: string;
  phone?: string | null;
  managerId?: number | null;
  receiveAlarmEmails: boolean;
}

export interface UpdateUserRequest {
  fullName: string;
  role: RbacRole;
  enabled: boolean;
  email: string;
  phone?: string | null;
  managerId?: number | null;
  receiveAlarmEmails: boolean;
}

/** Organizasyon şeması düğümü — düz üst/alt yapı (GET /api/users/org-chart). */
export interface OrgChartNode {
  id: number;
  name: string;
  username: string;
  role: RbacRole;
  email: string;
  phone: string | null;
  managerId: number | null;
  directReportsCount: number;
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
  const text = await res.text();
  return text ? (JSON.parse(text) as T) : (undefined as T);
}

export const getUsers = () => req<UserDto[]>("/admin/users");

export const createUser = (body: CreateUserRequest) =>
  req<UserDto>("/admin/users", { method: "POST", body: JSON.stringify(body) });

export const updateUser = (id: number, body: UpdateUserRequest) =>
  req<UserDto>(`/admin/users/${id}`, { method: "PUT", body: JSON.stringify(body) });

export const resetUserPassword = (id: number, password: string) =>
  req<{ message: string }>(`/admin/users/${id}/password`, {
    method: "POST",
    body: JSON.stringify({ password }),
  });

export const deleteUser = (id: number) =>
  req<void>(`/admin/users/${id}`, { method: "DELETE" });

/** Organizasyon şeması — tüm roller (Viewer+) erişebilir. */
export const getOrgChart = () => req<OrgChartNode[]>("/users/org-chart");
