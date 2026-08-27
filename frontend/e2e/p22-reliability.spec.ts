import { expect, test } from "@playwright/test";

test.use({ storageState: "test-results/auth/viewer.json" });

test("viewer can open reliability analytics and API does not fabricate empty MTTR", async ({ page }) => {
  await page.goto("/app/analytics/reliability");
  await expect(page.getByRole("heading", { name: "Reliability", exact: true })).toBeVisible();
  await expect(page.getByText(/Incident-derived MTTR/i)).toBeVisible();

  const response = await page.evaluate(async () => {
    const token = localStorage.getItem("edgegateway_token");
    const result = await fetch("/api/reliability", {
      headers: { Authorization: `Bearer ${token}` },
    });
    return { status: result.status, payload: await result.json() };
  });

  expect(response.status).toBe(200);
  expect(response.payload).toHaveProperty("incidentCount");
  expect(response.payload).toHaveProperty("mttr.coverage");
  if (response.payload.incidentCount === 0) {
    expect(response.payload.mttr.value).toBeNull();
    expect(response.payload.mttr.coverage.ratio).toBe(0);
  }
});
