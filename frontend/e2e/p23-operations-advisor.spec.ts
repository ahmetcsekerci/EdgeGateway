import { expect, test } from "@playwright/test";

test.use({ storageState: "test-results/auth/supervisor.json" });

test("supervisor can investigate with cited advisory-only fallback", async ({ page }) => {
  await page.goto("/app/analytics/operations-advisor");
  await expect(page.getByRole("heading", { name: "Operations Advisor" })).toBeVisible();
  await expect(page.getByText(/Human-in-the-loop/i)).toBeVisible();

  const result = await page.evaluate(async () => {
    const token = localStorage.getItem("edgegateway_token");
    const to = new Date();
    const from = new Date(to.getTime() - 24 * 60 * 60 * 1000);
    const response = await fetch("/api/ai/operations-investigate", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        Authorization: `Bearer ${token}`,
      },
      body: JSON.stringify({
        question: "What changed in the last day?",
        from: from.toISOString(),
        to: to.toISOString(),
        maximumEvidence: 500,
      }),
    });
    return { status: response.status, payload: await response.json() };
  });

  expect(result.status).toBe(200);
  expect(result.payload).toHaveProperty("context.evidence");
  expect(result.payload).toHaveProperty("advisory.humanReviewRequired");
  expect(result.payload.advisory.humanReviewRequired.length).toBeGreaterThan(0);
  expect(result.payload.advisory.confidence).toBeGreaterThanOrEqual(0);
  expect(result.payload.advisory.confidence).toBeLessThanOrEqual(1);

  // Stability host has no external AI key by design, so fail-safe behavior is part
  // of the browser qualification: no invented hypothesis and explicit human review.
  expect(result.payload.advisory.hypotheses).toEqual([]);
});
