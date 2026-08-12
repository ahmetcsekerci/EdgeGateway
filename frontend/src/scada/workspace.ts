export type LeftTool = "library" | "templates";
export type RightTool = "inspector" | "layers";

export interface WorkspacePreferences {
  leftOpen: boolean;
  rightOpen: boolean;
  leftTool: LeftTool;
  rightTool: RightTool;
  leftWidth: number;
  rightWidth: number;
}

export const WORKSPACE_STORAGE_KEY = "edge.scada.workspace.v1";
export const DEFAULT_WORKSPACE: WorkspacePreferences = {
  leftOpen: true, rightOpen: true, leftTool: "library", rightTool: "inspector",
  leftWidth: 248, rightWidth: 304,
};

const clamp = (value: unknown, min: number, max: number, fallback: number) =>
  typeof value === "number" && Number.isFinite(value) ? Math.min(max, Math.max(min, value)) : fallback;

export function validateWorkspacePreferences(value: unknown): WorkspacePreferences {
  if (!value || typeof value !== "object") return { ...DEFAULT_WORKSPACE };
  const v = value as Partial<WorkspacePreferences>;
  return {
    leftOpen: typeof v.leftOpen === "boolean" ? v.leftOpen : DEFAULT_WORKSPACE.leftOpen,
    rightOpen: typeof v.rightOpen === "boolean" ? v.rightOpen : DEFAULT_WORKSPACE.rightOpen,
    leftTool: v.leftTool === "templates" ? "templates" : "library",
    rightTool: v.rightTool === "layers" ? "layers" : "inspector",
    leftWidth: clamp(v.leftWidth, 208, 360, DEFAULT_WORKSPACE.leftWidth),
    rightWidth: clamp(v.rightWidth, 264, 400, DEFAULT_WORKSPACE.rightWidth),
  };
}

export function loadWorkspacePreferences(storage: Pick<Storage, "getItem"> = localStorage) {
  try { return validateWorkspacePreferences(JSON.parse(storage.getItem(WORKSPACE_STORAGE_KEY) ?? "null")); }
  catch { return { ...DEFAULT_WORKSPACE }; }
}

export function saveWorkspacePreferences(value: WorkspacePreferences, storage: Pick<Storage, "setItem"> = localStorage) {
  storage.setItem(WORKSPACE_STORAGE_KEY, JSON.stringify(validateWorkspacePreferences(value)));
}

export function panelsForWidth(width: number, prefs: WorkspacePreferences) {
  if (width < 1120) return { leftOpen: false, rightOpen: false };
  if (width < 1440) return { leftOpen: prefs.leftOpen, rightOpen: false };
  return { leftOpen: prefs.leftOpen, rightOpen: prefs.rightOpen };
}
