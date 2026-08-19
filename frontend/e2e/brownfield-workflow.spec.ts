import { expect, test, type Browser } from "@playwright/test";

const levels = { viewer: 0, operator: 100, supervisor: 200, admin: 300 } as const;
type Role = keyof typeof levels;

async function rolePage(browser: Browser, role: Role) {
  const context = await browser.newContext({
    baseURL: process.env.E2E_BASE_URL,
    storageState: `test-results/auth/${role}.json`,
  });
  return { context, page: await context.newPage() };
}

async function authenticatedStatus(page: import("@playwright/test").Page, path: string, method = "GET") {
  return page.evaluate(async ({ path, method }) => {
    const token = localStorage.getItem("edgegateway_token");
    return (await fetch(path, {
      method,
      headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" },
      body: method === "GET" ? undefined : "{}",
    })).status;
  }, { path, method });
}

for (const role of ["viewer", "operator", "supervisor", "admin"] as const) {
  test(`${role} brownfield workflow routes and APIs preserve engineering RBAC`, async ({ browser }) => {
    const { context, page } = await rolePage(browser, role);
    const engineering = levels[role] >= levels.supervisor;

    await page.goto("/app/engineering/commissioning");
    if (engineering) {
      await expect(page).toHaveTitle("Commissioning | EdgeGateway");
      await expect(page.getByRole("heading", { name: "Commissioning Projects" })).toBeVisible();
    } else {
      await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    }
    const commissioningStatus = await authenticatedStatus(page, "/api/commissioning/projects/");
    expect(commissioningStatus).toBe(engineering ? 200 : 403);

    await page.goto("/app/engineering/cutover");
    if (engineering) {
      await expect(page).toHaveTitle("Cutover | EdgeGateway");
      await expect(page.getByText(/cutover/i).first()).toBeVisible();
    } else {
      await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    }
    const cutoverReadStatus = await authenticatedStatus(page, "/api/migrations/nonexistent-brownfield-project/cutover/");
    if (engineering) expect([200, 404]).toContain(cutoverReadStatus);
    else expect(cutoverReadStatus).toBe(403);

    const approveStatus = await authenticatedStatus(
      page,
      "/api/migrations/nonexistent-brownfield-project/cutover/approve",
      "POST",
    );
    if (role === "admin") expect([404, 409]).toContain(approveStatus);
    else expect(approveStatus).toBe(403);

    await page.goto("/app/system/field-readiness");
    if (role === "admin") {
      await expect(page).toHaveTitle("Field Readiness | EdgeGateway");
      await expect(page.getByText(/field readiness/i).first()).toBeVisible();
    } else {
      await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    }

    await context.close();
  });
}
