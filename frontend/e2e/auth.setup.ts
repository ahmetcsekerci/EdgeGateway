import { mkdir } from "node:fs/promises";
import { expect, test } from "@playwright/test";

const roles = ["viewer", "operator", "supervisor", "admin"] as const;
const password = "Stability-Only-Password!42";

test("create reusable authenticated states through the real login UI", async ({ browser, baseURL }) => {
  await mkdir("test-results/auth", { recursive: true });

  // Provision all representative data only after Playwright's web-server probe
  // has proved real management-plane HTTP liveness. In particular, the STAB-4
  // 1,000-row fixture and four password hashes must never compete with Kestrel.
  const fixture = await fetch(`${baseURL}/__testing/reset`, {
    method: "POST",
    headers: { "X-Stability-Secret": process.env.STABILITY_TEST_SECRET! },
  });
  expect(fixture.ok).toBeTruthy();

  for (const role of roles) {
    const context = await browser.newContext({ baseURL });
    const page = await context.newPage();
    await page.goto("/login");
    await page.getByLabel(/username/i).fill(role);
    await page.getByLabel(/password/i).fill(password);
    await page.getByRole("button", { name: /login|sign in/i }).click();
    await expect(page).toHaveURL(/\/app/);
    await context.storageState({ path: `test-results/auth/${role}.json` });
    await context.close();
  }
});
