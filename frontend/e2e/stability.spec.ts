import { expect, test, type Browser, type Page, type TestInfo } from "@playwright/test";
import { canonicalRoutes, legacyRoutes } from "./routes";
import { PRODUCT_NAVIGATION, PRODUCT_ROUTES } from "../src/navigation/productNavigation";
import { readFile } from "node:fs/promises";

const password = "Stability-Only-Password!42";

const freshXlsxFixture = Buffer.from("UEsDBBQAAAAIAKmsEV2wXVXT/gAAADMCAAATAAAAW0NvbnRlbnRfVHlwZXNdLnhtbK1RvU7DMBDeeQrLaxU7ZUAINe1QYASG8gCHfUms+E8+t6Rvj5NCB1QQA9Pp7vuVvdqMzrIDJjLBN3wpas7Qq6CN7xr+unusbjmjDF6DDR4bfkTim/XVaneMSKyIPTW8zzneSUmqRwckQkRfkDYkB7msqZMR1AAdyuu6vpEq+Iw+V3ny4MXsHlvY28wexnI/NUloibPtiTmFNRxitEZBLrg8eP0tpvqMEEU5c6g3kRaFwOXliAn6OeFL+FweJxmN7AVSfgJXaHK08j2k4S2EQfzucqFnaFujUAe1d0UiKCYETT1idlbMUzgwfvGHAjOb5DyW/9zk7H8uIuc/X38AUEsDBBQAAAAIAKmsEV1+b8CFsQAAACoBAAALAAAAX3JlbHMvLnJlbHONzzsOwjAMBuCdU0TeaVoGhFBDF4TUFZUDhNR9qEkcJQHa25MRKgZGy/4/22U1G82e6MNIVkCR5cDQKmpH2wu4NZftAViI0rZSk0UBCwaoTpvyilrGlAnD6AJLiA0ChhjdkfOgBjQyZOTQpk5H3siYSt9zJ9Uke+S7PN9z/2nACmV1K8DXbQGsWRz+g1PXjQrPpB4GbfyxYzWRZOl7jAJmzV/kpzvRlCUUeDqGf714egNQSwMEFAAAAAgAqawRXSkSaQO9AAAAGwEAAA8AAAB4bC93b3JrYm9vay54bWyNj7tOxEAMRXu+YuSenSwFQlGSbRDS9ssHmIyTjDZjR/bw+nsM0fZUfule39OdvsoaPkgtC/dwPDQQiEdJmeceXi8v908QrCInXIWph28yOA133afo9U3kGlzP1sNS69bGaONCBe0gG7FfJtGC1Uedo21KmGwhqmWND03zGAtmht2h1f94yDTlkZ5lfC/EdTdRWrF6elvyZuDR/l7YsNfAWDz2BWdzkN/NOTknBG2zN3pOR4hDF2+ieAMbfgBQSwMEFAAAAAgAqawRXW8lzyC0AAAAKwEAABoAAAB4bC9fcmVscy93b3JrYm9vay54bWwucmVsc43PzQrCMAwA4LtPUXJ32TyIyLpdRNhV5gOULvthW1ua+rO3t3gQFQ+eQhLyJcnL+zyJK3kerJGQJSkIMto2g+kknOvjegeCgzKNmqwhCQsxlMUqP9GkQpzhfnAsImJYQh+C2yOy7mlWnFhHJnZa62cVYuo7dEqPqiPcpOkW/bsBX6ioGgm+ajIQ9eLoH9y27aDpYPVlJhN+7MCb9SP3RCGiyncUJLxKjM+QJVEFjNfgx4/FA1BLAwQUAAAACACprBFdmeANEUEBAACfAwAAGAAAAHhsL3dvcmtzaGVldHMvc2hlZXQxLnhtbHWT3WoDIRCF7/sUi/eJm6WUUlxDmp9SaEshW8it0UlW6uqikyZ5+7qhhBL0To/zyXiOw6anzhQ/4IN2tiaTcUkKsNIpbfc1+WpWo0dSBBRWCeMs1OQMgUz5HTs6/x1aACziBTbUpEXsnygNsoVOhLHrwcaTnfOdwLj1exp6D0JdoM7QqiwfaCe0JZxdtIVAwZl3x8LHRqIqh8VsQgqsibZGW1ijj7oOnCFvxP5VMYqc0UGg8g94zgEfooNE/TxX/+kdOulMglnkmLmzFiRGLxPUMkfNlPIQQgJZ5ZDBrObcpx70kmOWVmwN3HhGo+FX16ur61XmjpMJp/EudtumrM9RqwEoNm/rTSqAHPXu1PYQGtmnEshB8a9utdF4HgklegSfCiIH35dlWaViyAE74wSmMsgB6A+QCoD+GwF6nS3+C1BLAQIUAxQAAAAIAKmsEV2wXVXT/gAAADMCAAATAAAAAAAAAAAAAACAAQAAAABbQ29udGVudF9UeXBlc10ueG1sUEsBAhQDFAAAAAgAqawRXX5vwIWxAAAAKgEAAAsAAAAAAAAAAAAAAIABLwEAAF9yZWxzLy5yZWxzUEsBAhQDFAAAAAgAqawRXSkSaQO9AAAAGwEAAA8AAAAAAAAAAAAAAIABCQIAAHhsL3dvcmtib29rLnhtbFBLAQIUAxQAAAAIAKmsEV1vJc8gtAAAACsBAAAaAAAAAAAAAAAAAACAAfMCAAB4bC9fcmVscy93b3JrYm9vay54bWwucmVsc1BLAQIUAxQAAAAIAKmsEV2Z4A0RQQEAAJ8DAAAYAAAAAAAAAAAAAACAAd8DAAB4bC93b3Jrc2hlZXRzL3NoZWV0MS54bWxQSwUGAAAAAAUABQBFAQAAVgUAAAAA", "base64");
const emptyXlsxFixture = Buffer.from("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", "base64");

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

test("fresh canonical XLSX upload is async-safe, bounded, reviewed, and applied", async ({ request }) => {
  test.setTimeout(120_000);
  const state = JSON.parse(await readFile("test-results/auth/admin.json", "utf8"));
  const token = state.origins.flatMap((origin: { localStorage: Array<{ name: string; value: string }> }) => origin.localStorage)
    .find((item: { name: string }) => item.name === "edgegateway_token")?.value;
  expect(token).toBeTruthy();
  const headers = { Authorization: `Bearer ${token}`, "Content-Type": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" };
  const body = freshXlsxFixture;
  const preview = await request.post("/api/tag-engineering/imports/xlsx/preview", { headers, data: body });
  expect(preview.status(), await preview.text()).toBe(200);
  const plan = await preview.json();
  expect(plan.canApply, JSON.stringify(plan)).toBe(true);
  expect(plan.items).toHaveLength(1);
  const apply = await request.post("/api/tag-engineering/imports/apply", {
    headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" },
    data: { plan, reason: "Clean-install XLSX acceptance" },
  });
  expect(apply.status(), await apply.text()).toBe(200);
  const tags = await request.get("/api/tag-engineering/tags?page=1&pageSize=50&search=xlsx.fresh", { headers: { Authorization: `Bearer ${token}` } });
  expect((await tags.json()).items).toContainEqual(expect.objectContaining({ tagId: "xlsx.fresh" }));

  const malformed = await request.post("/api/tag-engineering/imports/xlsx/preview", { headers, data: Buffer.from("not a workbook") });
  expect(malformed.status()).toBe(400);
  expect(await malformed.text()).not.toContain("Synchronous operations are disallowed");
  const oversized = await request.post("/api/tag-engineering/imports/xlsx/preview", { headers, data: Buffer.alloc(10 * 1024 * 1024 + 1) });
  expect(oversized.status()).toBe(413);

  const empty = await request.post("/api/tag-engineering/imports/xlsx/preview", { headers, data: emptyXlsxFixture });
  expect(empty.status()).toBe(200);
  expect((await empty.json()).items).toHaveLength(0);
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
  // Inventory is derived from product metadata; adding a real product route must not require updating a magic number.
  expect(new Set(canonicalRoutes).size).toBe(PRODUCT_ROUTES.length + 1);
  const stop = diagnostics(page, testInfo);
  for (const route of canonicalRoutes.filter((route) => route !== "/login")) {
    const started = performance.now();
    await page.goto(route);
    await expectRendered(page);
    await page.waitForLoadState("networkidle");
    await page.waitForTimeout(250);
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

test("sidebar, workspace cards, contextual rows, and history use client navigation", async ({ page }, testInfo) => {
  await page.goto("/app/engineering/data-routes");
  await page.waitForLoadState("networkidle");
  await page.reload();
  await expect(page.getByRole("heading", { name: "Data Routes" })).toBeVisible();
  await page.waitForLoadState("networkidle");
  const stop = diagnostics(page, testInfo);
  const documents: string[] = [];
  page.on("request", request => { if (request.resourceType() === "document") documents.push(request.url()); });
  await page.getByRole("link", { name: "Connections", exact: true }).click();
  await expect(page).toHaveURL(/\/app\/engineering\/connectivity$/);
  await page.goBack();
  await expect(page).toHaveURL(/\/app\/engineering\/data-routes$/);
  await page.goForward();
  await expect(page).toHaveURL(/\/app\/engineering\/connectivity$/);
  await page.getByRole("link", { name: "Overview", exact: true }).click();
  await page.getByRole("link", { name: "Tag Engineering", exact: true }).click();
  await page.getByTitle("Open tag details").first().click();
  await expect(page).toHaveURL(/\/app\/tags\//);
  await expect(page.getByText("Line Temperature").first()).toBeVisible();
  // Diagnostics begin after the deliberate refresh; every observed action/history transition stays in the SPA.
  expect(documents).toHaveLength(0);
  await stop();
});

test("canonical and contextual routes expose identifying document titles", async ({ page }) => {
  for (const route of canonicalRoutes.filter(route => route !== "/login")) {
    await page.goto(route);
    const metadata = route === "/login" ? undefined : PRODUCT_ROUTES.find(candidate =>
      candidate.path === route || candidate.path === "/app/tags/:id" && route.startsWith("/app/tags/"));
    await expect(page).toHaveTitle(route === "/login" ? "Sign in | EdgeGateway" : `${metadata!.title} | EdgeGateway`);
  }
});

for (const role of ["viewer", "operator", "supervisor", "admin"] as const) {
  test(`${role} navigation and protected deep links match the role matrix`, async ({ browser }) => {
    const { context, page } = await rolePage(browser, role);
    const navigation = page.getByRole("navigation", { name: "Product navigation" });
    await expect(navigation).toBeVisible();
    const levels = { viewer: 0, operator: 100, supervisor: 200, admin: 300 };
    for (const item of PRODUCT_NAVIGATION.flatMap(group => group.items)) {
      const link = navigation.getByRole("link", { name: item.label, exact: true });
      if (levels[role] >= levels[item.minRole]) await expect(link).toBeVisible();
      else await expect(link).toHaveCount(0);
    }
    await page.goto("/app/engineering/tags");
    if (role === "admin" || role === "supervisor") await expectRendered(page);
    else await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    await page.goto("/app/engineering/migrations");
    if (role === "admin" || role === "supervisor") {
      await expectRendered(page);
      await expect(page.getByRole("heading", { name: "Migration Studio" })).toBeVisible();
    } else await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    const migrationApiStatus = await page.evaluate(async () => (await fetch("/api/migrations/", {
      headers: { Authorization: `Bearer ${localStorage.getItem("edgegateway_token")}` },
    })).status);
    expect(migrationApiStatus).toBe(role === "admin" || role === "supervisor" ? 200 : 403);
    await page.goto("/app/maintenance/work-orders");
    if (role === "viewer") await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    else await expectRendered(page);
    await page.goto("/app/system/users/org-chart");
    if (role === "admin") await expectRendered(page);
    else await expect(page.getByText(/403.*Access Denied/i)).toBeVisible();
    const backendStatus = await page.evaluate(async () => (await fetch("/api/admin/users", {
      headers: { Authorization: `Bearer ${localStorage.getItem("edgegateway_token")}` },
    })).status);
    expect(backendStatus).toBe(role === "admin" ? 200 : 403);
    await context.close();
  });
}

test("successful real login reaches the authenticated application", async ({ browser }) => {
  const context = await browser.newContext({
    baseURL: process.env.E2E_BASE_URL,
    storageState: { cookies: [], origins: [] },
  });
  const page = await context.newPage();
  await page.goto("/login");
  await expect(page).toHaveTitle("Sign in | EdgeGateway");
  await page.evaluate(() => localStorage.clear());
  await realLogin(page);
  await expectRendered(page);
  await context.close();
});

test("invalid credentials show login-specific feedback without claiming the session expired", async ({ browser }) => {
  const context = await browser.newContext({
    baseURL: process.env.E2E_BASE_URL,
    storageState: { cookies: [], origins: [] },
  });
  const page = await context.newPage();
  await page.goto("/login");
  await page.getByLabel(/username/i).fill("not-a-user");
  await page.getByLabel(/password/i).fill("not-the-password");
  await page.getByRole("button", { name: /login|sign in/i }).click();
  await expect(page).toHaveURL(/\/login$/);
  await expect(page.getByRole("alert")).toHaveText("Invalid username or password.");
  await expect(page.getByText(/session expired/i)).toHaveCount(0);
  await context.close();
});

test("user editor enforces the production password length policy", async ({ page }) => {
  await page.goto("/app/system/gateway");
  await page.getByRole("button", { name: "Users", exact: true }).click();
  await page.getByRole("button", { name: "New User" }).click();
  const dialog = page.getByRole("dialog", { name: "New User" });
  const save = dialog.getByRole("button", { name: "Save" });
  const passwordField = dialog.locator('input[type="password"]');
  await dialog.getByLabel("Username", { exact: true }).fill("password-policy-proof");
  await dialog.getByRole("textbox", { name: /^Email/ }).fill("password-policy@stability.invalid");
  await passwordField.fill("12345678901");
  await expect(save).toBeDisabled();
  await expect(dialog.getByText("Password must contain 12–128 characters.")).toBeVisible();
  await expect(passwordField).toHaveAttribute("minlength", "12");
  await expect(passwordField).toHaveAttribute("maxlength", "128");
  await passwordField.fill("123456789012");
  await expect(save).toBeEnabled();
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

test("a session that expires during an API request logs out consistently", async ({ page }) => {
  await page.goto("/app");
  await page.route("**/api/tags", route => route.fulfill({ status: 401, contentType: "application/json", body: '{"error":"expired"}' }));
  await page.getByRole("link", { name: "Tags", exact: true }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test("tag, work-order, and layout mutations remain consistent across consumers without reload", async ({ page }, testInfo) => {
  const stop = diagnostics(page, testInfo);
  await page.goto("/app/engineering/tags");
  const result = await page.evaluate(async () => {
    const token = localStorage.getItem("edgegateway_token");
    const headers = { "Content-Type": "application/json", Authorization: `Bearer ${token}` };
    const api = async (path: string, init: RequestInit = {}) => {
      const response = await fetch(`/api${path}`, { ...init, headers });
      if (!response.ok) throw new Error(`${init.method ?? "GET"} ${path}: ${response.status}`);
      return response.status === 204 ? undefined : response.json();
    };
    const fixtureTags = await api("/tags");
    const source = fixtureTags[0];
    await api("/tags", { method: "POST", body: JSON.stringify({ ...source, id: undefined, tagId: "stab3.cross.page", name: "STAB-3 Cross Page" }) });
    const createdTag = (await api("/tags")).find((tag: { tagId: string }) => tag.tagId === "stab3.cross.page");
    if (createdTag?.id == null) throw new Error("Created STAB-3 tag was not returned by the canonical list");
    const updatedTag = await api(`/tags/${createdTag.id}`, { method: "PUT", body: JSON.stringify({ ...createdTag, name: "STAB-3 Cross Page Updated" }) });
    const order = await api("/workorders", { method: "POST", body: JSON.stringify({ title: "STAB-3 Cross Page Order", description: "Disposable consistency proof", priority: "Medium" }) });
    const updatedOrder = await api(`/workorders/${order.id}`, { method: "PUT", body: JSON.stringify({ title: "STAB-3 Cross Page Order Updated", priority: "High", status: "InProgress" }) });
    const layouts = await api("/layouts?type=scada_process");
    const layout = await api("/layouts", { method: "POST", body: JSON.stringify({ ...layouts[0], id: "stab3-cross-page-layout", name: "STAB-3 Cross Page Layout", isDefault: false }) });
    const updatedLayout = await api("/layouts", { method: "POST", body: JSON.stringify({ ...layout, name: "STAB-3 Cross Page Layout Updated" }) });
    return { tagId: updatedTag.id, orderId: updatedOrder.id, layoutId: updatedLayout.id };
  });

  await clientNavigate(page, "/app");
  await clientNavigate(page, "/app/engineering/tags");
  await page.getByPlaceholder("Search tags...").fill("stab3.cross.page");
  await expect(page.getByText("STAB-3 Cross Page Updated")).toBeVisible();
  await page.getByTitle("Open tag details").click();
  await expect(page.getByText("STAB-3 Cross Page Updated").first()).toBeVisible();
  await page.getByRole("link", { name: "Work Orders", exact: true }).click();
  await expect(page.getByText("STAB-3 Cross Page Order Updated")).toBeVisible();
  await clientNavigate(page, "/app/engineering/visualization/process-screens");
  await expect(page.locator("option", { hasText: "STAB-3 Cross Page Layout Updated" })).toHaveCount(1);
  await clientNavigate(page, `/app/tags/${result.tagId}`);
  await expect(page.getByText("STAB-3 Cross Page Updated").first()).toBeVisible();

  await page.evaluate(async ({ tagId, orderId, layoutId }) => {
    const token = localStorage.getItem("edgegateway_token");
    const headers = { Authorization: `Bearer ${token}` };
    for (const path of [`/api/tags/${tagId}`, `/api/workorders/${orderId}`, `/api/layouts/${layoutId}`]) {
      const response = await fetch(path, { method: "DELETE", headers });
      await response.text();
      if (!response.ok) throw new Error(`Delete failed: ${response.status}`);
    }
  }, result);
  await clientNavigate(page, "/app/engineering/tags");
  await page.getByPlaceholder("Search tags...").fill("stab3.cross.page");
  await expect(page.getByText("No tags found.")).toBeVisible();
  await clientNavigate(page, "/app/maintenance/work-orders");
  await expect(page.getByText("STAB-3 Cross Page Order Updated")).toHaveCount(0);
  await clientNavigate(page, "/app/engineering/visualization/process-screens");
  await expect(page.locator("option", { hasText: "STAB-3 Cross Page Layout Updated" })).toHaveCount(0);
  await stop();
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
  await expect(page.getByTitle("Live data disconnected").getByText("Disconnected", { exact: true })).toBeVisible();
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
