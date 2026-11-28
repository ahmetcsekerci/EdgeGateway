import { request } from "./client";

export interface DemoModeSettings {
  enabled: boolean;
}

export function getDemoMode(signal?: AbortSignal): Promise<DemoModeSettings> {
  return request<DemoModeSettings>("/config/demo-mode", { signal });
}

export function updateDemoMode(enabled: boolean): Promise<DemoModeSettings> {
  return request<DemoModeSettings>("/config/demo-mode", {
    method: "PUT",
    body: JSON.stringify({ enabled }),
  });
}
