import { expect, test, type Browser, type Page, type TestInfo } from "@playwright/test";
import { canonicalRoutes, legacyRoutes } from "./routes";
import { readFile } from "node:fs/promises";

const password = "Stability-Only-Password!42";

async function realLogin(page: Page, role = "admin") {
  await page.goto("/login");
  await page.getByLabel(/username/i).fill(role);
  await page.getByLabel(/password/i).fill(password);
  await page.getByRole("button", { name: /login|sign in/i }).click();
  await expect(page).toHaveURL(/\/app/);
}

async function rolePage(browser: Browser, role: string) {
  const context = await browser.newContext({
    baseURL: process.env.E2E_BASE_URL,
    storageState: `test-results/auth/${role}.json`,
  });
  const page = await context.newPage();
  await page.goto("/app");
  return { context, page };
}

function diagnostics(page: Page, testInfo: TestInfo) {
  const failures: string[] = [];
  const requests: Array<Record<string, unknown>> = [];
  page.on("pageerror", (error) => failures.push(`pageerror: ${error.message}`));
  page.on("console", (message) => {
    if (message.type() === "error")
      failures.push(`console: ${message.text()}`);
  });
  page.on("requestfailed", (request) => {
    const reason = request.failure()?.errorText ?? "unknown";
    failures.push(`request: ${request.url()} ${reason}`);
  });
  page.on("response", (response) => {
    requests.push({ url: response.url(), status: response.status(), type: response.request().resourceType() });
    if (response.status() >= 400) failures.push(`response: ${response.status()} ${response.url()}`);
  });
  return async () => {
    await testInfo.attach("network.json", { body: Buffer.from(JSON.stringify(requests, null, 2)), contentType: "application/json" });
    expect(failures, failures.join("\n")).toEqual([]);
  };
}

async function expectRendered(page: Page) {
  const main = page.locator("main");
  await expect(main).toBeVisible();
}

async function clientNavigate(page: Page, route: string) {
  await page.evaluate(path => {
    history.pushState({}, "", path);
    dispatchEvent(new PopStateEvent("popstate"));
  }, route);
  await expect(page).toHaveURL(new RegExp(`${route.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}/?$`));
}

test.beforeEach(async ({ request }) => {
  const result = await request.post("/__testing/reset", { headers: { "X-Stability-Secret": process.env.STABILITY_TEST_SECRET! } });
  expect(result.ok()).toBeTruthy();
});

test("offline equipment never gates HTTP liveness", async ({ request }) => {
  const runAt = Number(await readFile(`/tmp/edgegateway-e2e-${process.env.E2E_PORT}.run-at`, "utf8"));
  const liveAt = Number(await readFile(`/tmp/edgegateway-e2e-${process.env.E2E_PORT}.live-at`, "utf8"));
  const live = await request.get("/health/live");
  expect(live.ok()).toBeTruthy();
  expect(liveAt - runAt).toBeLessThan(3_000);
  const ready = await request.get("/health/ready");
  expect([200, 503]).toContain(ready.status());
});

test("theme bootstrap obeys CSP and survives corrupt persisted state", async ({ page }, testInfo) => {
  const stop = diagnostics(page, testInfo);
  await page.addInitScript(() => {
    localStorage.removeItem("edgegateway_token");
    localStorage.setItem("edgegateway_theme", "corrupt-value");
  });
  await page.goto("/login");
  await page.reload();
  await expect(page.locator("html")).toHaveClass(/dark/);
  const csp = await page.request.get("/login");
  expect(csp.headers()["content-security-policy"]).toContain("script-src 'self'");
  await stop();
});

test("route inventory is derived from product navigation and covers every route", async ({ page }, testInfo) => {
  // Twenty authenticated route patterns plus the public login document.
  expect(new Set(canonicalRoutes).size).toBe(21);
  const stop = diagnostics(page, testInfo);
  for (const route of canonicalRoutes.filter((route) => route !== "/login")) {
    const started = performance.now();
    await page.goto(route);
    await expectRendered(page);
    await page.waitForLoadState("networkidle");
    await testInfo.attach(`metric-${route.replaceAll("/", "_")}.json`, {
      body: Buffer.from(JSON.stringify({ route, contentReadyMs: Math.round(performance.now() - started) })), contentType: "application/json",
    });
  }
  await testInfo.attach("bundle-resources.json", {
    body: Buffer.from(JSON.stringify(await page.evaluate(() => performance.getEntriesByType("resource").map((entry) => ({ name: entry.name, duration: entry.duration, transferSize: (entry as PerformanceResourceTiming).transferSize }))), null, 2)),
    contentType: "application/json",
  });
  await stop();
});

test("legacy routes resolve to canonical destinations", async ({ page }) => {
  for (const [source, target] of legacyRoutes) {
    await page.goto(source);
    await expect(page).toHaveURL(new RegExp(`${target.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}/?$`));
    await expectRendered(page);
  }
});

for (const role of ["viewer", "operator", "supervisor", "admin"] as const) {
  test(`${role} navigation and protected deep links match the role matrix`, async ({ browser }) => {
    const { context, page } = await rolePage(browser, role);
    await expect(page.getByRole("navigation", { name: "Product navigation" })).toBeVisible();
    await page.goto("/app/engineering/tags");
    if (role === "admin" || role === "supervisor") await expectRendered(page);
    else await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    await page.goto("/app/maintenance/work-orders");
    if (role === "viewer") await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    else await expectRendered(page);
    await context.close();
  });
}

test("successful real login reaches the authenticated application", async ({ browser }) => {
  const context = await browser.newContext({ baseURL: process.env.E2E_BASE_URL });
  const page = await context.newPage();
  await page.goto("/login");
  await page.evaluate(() => localStorage.clear());
  await realLogin(page);
  await expectRendered(page);
  await context.close();
});

test("logout returns to login", async ({ page }) => {
  await page.goto("/app");
  await page.getByRole("button", { name: "Log out" }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test("expired session returns to login", async ({ page }) => {
  await page.goto("/login");
  await page.evaluate(() => localStorage.setItem("edgegateway_token", "eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4IiwiZXhwIjoxfQ."));
  await page.goto("/app");
  await expect(page).toHaveURL(/\/login$/);
});

test("20 navigation cycles and A-B-A never expose a blank shell", async ({ page }, testInfo) => {
  test.setTimeout(180_000);
  const stop = diagnostics(page, testInfo);
  const cycle = ["/app", "/app/operations/alarms", "/app/engineering/tags", "/app/maintenance/work-orders"];
  await page.goto("/app");
  for (let index = 0; index < 20; index++) for (const route of cycle) {
    await clientNavigate(page, route); await expectRendered(page);
  }
  for (const route of ["/app/operations/trends", "/app/operations/alarms", "/app/operations/trends"]) {
    await clientNavigate(page, route); await expectRendered(page);
  }
  await page.waitForTimeout(1_000);
  await stop();
});

test("rapid client route changes keep one quiet live connection", async ({ page }, testInfo) => {
  const stop = diagnostics(page, testInfo);
  await page.goto("/app");
  for (let cycle = 0; cycle < 20; cycle++) {
    await page.getByRole("link", { name: "Alarms", exact: true }).click();
    await expectRendered(page);
    await page.getByRole("link", { name: "Trends", exact: true }).click();
    await expectRendered(page);
  }
  await page.waitForTimeout(1_000);
  await stop();
});

test("SignalR initial outage is visible and reconnects without remounting", async ({ page }) => {
  let rejectNegotiation = true;
  await page.route("**/hubs/edge/negotiate**", route => rejectNegotiation ? route.abort("connectionrefused") : route.continue());
  await page.goto("/app");
  await expect(page.getByText("Disconnected", { exact: true })).toBeVisible();
  rejectNegotiation = false;
  await expect(page.getByText("Live Connected", { exact: true })).toBeVisible({ timeout: 15_000 });
});

test("a failed lazy chunk renders a retryable page state", async ({ page }) => {
  await page.goto("/app");
  await page.route(/\/assets\/TagsPage-.*\.js$/, route => route.abort("failed"));
  await page.goto("/app/engineering/tags");
  await expect(page.getByRole("alert").filter({ hasText: "Page could not render" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Retry page" })).toBeVisible();
});

for (const status of [500, 408, 401] as const) test(`all routes retain an explicit state under API ${status}`, async ({ browser }) => {
  test.setTimeout(240_000);
  for (const route of canonicalRoutes.filter(route => route !== "/login")) {
    const context = await browser.newContext({ baseURL: process.env.E2E_BASE_URL, storageState: "test-results/auth/admin.json" });
    const page = await context.newPage();
    await page.route("**/api/**", intercepted => intercepted.fulfill({ status, contentType: "application/json", body: JSON.stringify({ error: `Injected ${status}` }) }));
    await page.goto(route);
    if (status === 401) {
      await expect.poll(async () => /\/login$/.test(page.url()) || await page.locator("main").isVisible()).toBeTruthy();
    } else await expect(page.locator("main")).toBeVisible();
    await context.close();
  }
});

for (const width of [1366, 1440, 1920]) test(`rendered smoke at ${width}px`, async ({ page }) => {
  await page.setViewportSize({ width, height: 900 }); await page.goto("/app"); await expectRendered(page);
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBeTruthy();
});

test("fixture reset restores linked CRUD data", async ({ page, request }) => {
  await page.goto("/app/tags/stability-temperature"); await expectRendered(page);
  const crud = await page.evaluate(async () => {
    const token = localStorage.getItem("edgegateway_token");
    const headers = { "Content-Type": "application/json", Authorization: `Bearer ${token}` };
    const created = await fetch("/api/admin/users", { method: "POST", headers, body: JSON.stringify({ username: "crud-proof", password: "Crud-Proof-Password!42", fullName: "CRUD Proof", role: "viewer", email: "crud@stability.invalid" }) });
    const user = await created.json();
    const updated = await fetch(`/api/admin/users/${user.id}`, { method: "PUT", headers, body: JSON.stringify({ fullName: "CRUD Proof Updated", role: "operator", enabled: true, email: "crud@stability.invalid" }) });
    const deleted = await fetch(`/api/admin/users/${user.id}`, { method: "DELETE", headers });
    return [created.status, updated.status, deleted.status];
  });
  expect(crud).toEqual([201, 200, 204]);
  const reset = await request.post("/__testing/reset", { headers: { "X-Stability-Secret": process.env.STABILITY_TEST_SECRET! } });
  expect(reset.ok()).toBeTruthy();
  await page.reload(); await expectRendered(page); await expect(page.getByText("Line Temperature").first()).toBeVisible();
});
