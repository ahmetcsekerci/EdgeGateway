import { expect, test } from "@playwright/test";

test.use({ storageState: "test-results/auth/admin.json" });

test("admin can generate a bounded support bundle zip", async ({ page }) => {
  await page.goto("/app/system/support-bundle");
  await expect(page.getByRole("heading", { name: "Support Bundle" })).toBeVisible();
  await expect(page.getByText(/No database export/i)).toBeVisible();

  const result = await page.evaluate(async () => {
    const token = localStorage.getItem("edgegateway_token");
    const response = await fetch("/api/admin/support-bundle", {
      method: "POST",
      headers: { Authorization: `Bearer ${token}` },
    });
    const blob = await response.blob();
    return {
      status: response.status,
      contentType: response.headers.get("Content-Type"),
      disposition: response.headers.get("Content-Disposition"),
      size: blob.size,
      prefix: Array.from(new Uint8Array(await blob.slice(0, 4).arrayBuffer())),
    };
  });

  expect(result.status).toBe(200);
  expect(result.contentType).toContain("application/zip");
  expect(result.disposition).toMatch(/edgegateway-support/i);
  expect(result.size).toBeGreaterThan(100);
  expect(result.prefix.slice(0, 2)).toEqual([0x50, 0x4b]);
});
