import { describe, expect, it } from "vitest";
import { dueDateToIso } from "./workorders";

describe("work-order due-date wire contract", () => {
  it("preserves the selected local calendar day in the API instant", () => {
    const iso = dueDateToIso("2026-08-28");
    expect(iso).not.toBeNull();
    const local = new Date(iso!);
    expect([local.getFullYear(), local.getMonth() + 1, local.getDate()]).toEqual([2026, 8, 28]);
  });

  it("does not send malformed or empty date values", () => {
    expect(dueDateToIso("")).toBeNull();
    expect(dueDateToIso("28/08/2026")).toBeNull();
  });
});
