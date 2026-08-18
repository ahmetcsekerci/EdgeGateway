import { describe, expect, it } from "vitest";
import {
  isDraftState,
  isShadowState,
  migrationStateName,
  parityStatusName,
} from "./migrations";

describe("migration API enum compatibility", () => {
  it("accepts ASP.NET numeric migration states", () => {
    expect(isDraftState(0)).toBe(true);
    expect(isShadowState(1)).toBe(true);
    expect(migrationStateName(0)).toBe("Draft");
    expect(migrationStateName(1)).toBe("Shadow");
    expect(migrationStateName(2)).toBe("Ready for review");
  });

  it("also accepts future string enum serialization without changing UI behavior", () => {
    expect(isDraftState("Draft")).toBe(true);
    expect(isShadowState("Shadow")).toBe(true);
    expect(migrationStateName("Approved")).toBe("Approved");
  });

  it("labels parity status values from the backend contract", () => {
    expect(parityStatusName(0)).toBe("Passing");
    expect(parityStatusName(1)).toBe("Diverged");
    expect(parityStatusName(2)).toBe("Missing reference");
    expect(parityStatusName(6)).toBe("Bad Edge quality");
    expect(parityStatusName("StaleEdgeValue")).toBe("StaleEdgeValue");
  });
});
