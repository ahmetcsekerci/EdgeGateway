import { describe, expect, it } from "vitest";
import { DEFAULT_WORKSPACE, loadWorkspacePreferences, panelsForWidth, validateWorkspacePreferences } from "./workspace";
import { getWidgetDefinition } from "@/components/scada-widgets/registry";

describe("SCADA workspace preferences", () => {
  it("uses safe defaults for invalid persistence", () => {
    expect(loadWorkspacePreferences({ getItem: () => "not json" })).toEqual(DEFAULT_WORKSPACE);
    expect(validateWorkspacePreferences({ leftWidth: -20, rightWidth: 9000 }).leftWidth).toBe(208);
    expect(validateWorkspacePreferences({ leftWidth: -20, rightWidth: 9000 }).rightWidth).toBe(400);
  });
  it("restores panel choices", () => {
    expect(loadWorkspacePreferences({ getItem: () => JSON.stringify({ leftOpen: false, rightTool: "layers" }) })).toMatchObject({ leftOpen: false, rightTool: "layers" });
  });
  it("protects the canvas at narrower workstation widths", () => {
    expect(panelsForWidth(1366, DEFAULT_WORKSPACE)).toEqual({ leftOpen: true, rightOpen: false });
    expect(panelsForWidth(1024, DEFAULT_WORKSPACE)).toEqual({ leftOpen: false, rightOpen: false });
  });
  it("renders template instances instead of unknown-widget placeholders", () => {
    expect(getWidgetDefinition("symbolInstance")?.component).toBeTruthy();
    expect(getWidgetDefinition("faceplateInstance")?.component).toBeTruthy();
  });
});
