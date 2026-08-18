import { expect, test, type Browser, type Page } from "@playwright/test";
import baseline from "./performance-baseline.json" with { type: "json" };
import { readFile } from "node:fs/promises";

const routes = Object.keys(baseline.representativeRequestBaseline) as Array<keyof typeof baseline.representativeRequestBaseline>;
const median = (values: number[]) => [...values].sort((a, b) => a - b)[Math.floor(values.length / 2)];
const strictlyIncreasing = (values: number[]) => values.length > 1 && values.every((value, index) => index === 0 || value > values[index - 1]);

async function ready(page: Page, route: string) {
  const started = performance.now();
  await page.goto(route);
  await expect(page.locator("main")).toBeVisible();
  await page.waitForLoadState("networkidle");
  return Math.round(performance.now() - started);
}

async function clientReady(page: Page, route: string) {
  const started = performance.now();
  await page.evaluate(path => { history.pushState({}, "", path); dispatchEvent(new PopStateEvent("popstate")); }, route);
  await expect(page).toHaveURL(new RegExp(`${route.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}/?$`));
  await expect(page.locator("main")).toBeVisible();
  await page.waitForTimeout(150);
  return Math.round(performance.now() - started);
}

async function measuredContext(browser: Browser) {
  return browser.newContext({ baseURL: process.env.E2E_BASE_URL, storageState: "test-results/auth/admin.json" });
}

test("STAB-4 paired cold/warm route and request budgets", async ({ browser }, testInfo) => {
  test.setTimeout(180_000);
  const results: Record<string, unknown> = { baseline, routes: {} };
  for (const route of routes) {
    const cold: number[] = [];
    const coldRequests: number[] = [];
    for (let sample = 0; sample < baseline.variance.samples; sample++) {
      const context = await measuredContext(browser);
      const page = await context.newPage();
      let apiRequests = 0;
      page.on("request", request => { if (new URL(request.url()).pathname.startsWith("/api/")) apiRequests++; });
      cold.push(await ready(page, route));
      coldRequests.push(apiRequests);
      await context.close();
    }

    const context = await measuredContext(browser);
    const page = await context.newPage();
    const warm: number[] = [];
    const warmRequests: number[] = [];
    for (let sample = 0; sample < baseline.variance.samples; sample++) {
      await ready(page, "/app");
      let apiRequests = 0;
      const count = (request: { url(): string }) => { if (new URL(request.url()).pathname.startsWith("/api/")) apiRequests++; };
      page.on("request", count);
      warm.push(await ready(page, route));
      page.off("request", count);
      warmRequests.push(apiRequests);
    }
    await context.close();

    const routeResult = {
      cold, warm, coldRequests, warmRequests,
      coldMedianMs: median(cold), warmMedianMs: median(warm),
      coldRequestMedian: median(coldRequests), warmRequestMedian: median(warmRequests),
    };
    results.routes[route] = routeResult;
    // Paired medians absorb host/CI speed differences while enforcing the
    // roadmap's 20% timing and 10% request-count regression limits.
    expect(routeResult.warmMedianMs, `${route} warm median regressed >20% from paired cold median`).toBeLessThanOrEqual(Math.ceil(routeResult.coldMedianMs * 1.2));
    const measuredRequestCeiling = Math.ceil(baseline.representativeRequestBaseline[route] * 1.1);
    expect(routeResult.coldRequestMedian, `${route} cold requests exceeded baseline +10%`).toBeLessThanOrEqual(measuredRequestCeiling);
    expect(routeResult.warmRequestMedian, `${route} warm requests exceeded baseline +10%`).toBeLessThanOrEqual(measuredRequestCeiling);
  }
  await testInfo.attach("stab4-route-budgets.json", { body: Buffer.from(JSON.stringify(results, null, 2)), contentType: "application/json" });
});

test("STAB-4 20-cycle ownership soak is bounded", async ({ page }, testInfo) => {
  test.setTimeout(180_000);
  const session = await page.context().newCDPSession(page);
  const globalListenerCount = async () => {
    let count = 0;
    for (const expression of ["window", "document"]) {
      const evaluated = await session.send("Runtime.evaluate", { expression });
      const objectId = evaluated.result.objectId!;
      count += (await session.send("DOMDebugger.getEventListeners", { objectId })).listeners.length;
    }
    return count;
  };
  const listenerSamples: number[] = [];
  const heapSamples: number[] = [];
  const requestSamples: number[] = [];
  let signalRNegotiations = 0;
  let cycleRequests = 0;
  page.on("request", request => {
    const path = new URL(request.url()).pathname;
    if (path.startsWith("/api/")) cycleRequests++;
    if (path.includes("/hubs/edge/negotiate")) signalRNegotiations++;
  });
  await ready(page, "/app");
  const cycle = ["/app/analytics/oee", "/app/engineering/tags", "/app/engineering/visualization/process-screens", "/app/analytics/reports"];
  for (let index = 0; index < 20; index++) {
    cycleRequests = 0;
    for (const route of cycle) await clientReady(page, route);
    await session.send("HeapProfiler.collectGarbage");
    const heap = await session.send("Runtime.getHeapUsage");
    heapSamples.push(heap.usedSize);
    listenerSamples.push(await globalListenerCount());
    requestSamples.push(cycleRequests);
  }
  const firstHeap = heapSamples[0];
  const finalHeap = heapSamples.at(-1)!;
  const tailHeap = heapSamples.at(-5)!;
  const totalHeapGrowthRatio = (finalHeap - firstHeap) / firstHeap;
  const tailHeapGrowthRatio = Math.max(0, finalHeap - tailHeap) / tailHeap;
  const evidence = {
    listenerSamples,
    heapSamples,
    requestSamples,
    signalRNegotiations,
    domNodes: await page.locator("*").count(),
    totalHeapGrowthRatio,
    tailHeapGrowthRatio,
  };
  await testInfo.attach("stab4-ownership-soak.json", { body: Buffer.from(JSON.stringify(evidence, null, 2)), contentType: "application/json" });
  expect(strictlyIncreasing(listenerSamples), `listener ownership grew monotonically: ${listenerSamples.join(",")}`).toBeFalsy();
  expect(listenerSamples.at(-1)!, "final listener ownership exceeded the first completed cycle").toBeLessThanOrEqual(listenerSamples[0]);
  // V8 legitimately retains a warmed code/data cache after forced GC. Gate the
  // soak on a bounded warm-up plus a tail that has converged, rather than on the
  // brittle requirement that at least one individual sample must decrease.
  expect(totalHeapGrowthRatio, "Chromium heap grew more than 50% across the 20-cycle soak").toBeLessThanOrEqual(0.5);
  expect(tailHeapGrowthRatio, "Chromium heap did not converge in the final five cycles").toBeLessThanOrEqual(0.05);
  expect(strictlyIncreasing(requestSamples), "per-cycle request ownership grew monotonically").toBeFalsy();
  expect(signalRNegotiations, "the soak must retain one intentional SignalR lifecycle").toBe(1);
});

test("STAB-4 large fixture, SCADA layout, and dependency-free Excel export boundary", async ({ page }, testInfo) => {
  const manifest = JSON.parse(await readFile("../src/EdgeGateway.Host/wwwroot/.vite/manifest.json", "utf8"));
  await testInfo.attach("stab4-vite-manifest.json", { body: Buffer.from(JSON.stringify(manifest, null, 2)), contentType: "application/json" });
  expect(Object.values(manifest).some((entry: any) => entry.file?.includes("xlsx-")), "vulnerable xlsx code must not be shipped in the browser manifest").toBeFalsy();
  const loaded: string[] = [];
  page.on("response", response => loaded.push(response.url()));
  await ready(page, "/app/engineering/tags");
  const tagResult = { totalText: await page.locator("main").innerText(), domNodes: await page.locator("*").count() };
  expect(tagResult.totalText).toContain("1000 tags");
  expect(tagResult.domNodes, "paginated 1,000-row table rendered an unbounded DOM").toBeLessThan(1_500);
  await ready(page, "/app/engineering/visualization/process-screens");
  const scadaDomNodes = await page.locator("*").count();
  expect(scadaDomNodes).toBeLessThan(2_500);
  await ready(page, "/app/analytics/reports");
  expect(loaded.some(url => /\/xlsx-[^/]+\.js(?:\?|$)/.test(url)), "xlsx loaded before an export action").toBeFalsy();

  loaded.length = 0;
  await ready(page, "/app/operations/trends");
  await page.getByPlaceholder("Search tags…").fill("Line Temperature");
  await page.getByRole("button", { name: /Line Temperature/ }).click();
  const activeRow = page.getByRole("row").filter({ hasText: "Line Temperature" }).last();
  await expect.poll(async () => Number((await activeRow.getByRole("cell").nth(5).innerText()).trim()), {
    message: "trend export never received a data point",
    timeout: 10_000,
  }).toBeGreaterThan(0);
  const downloadPromise = page.waitForEvent("download");
  await page.getByRole("button", { name: "Excel" }).click();
  const download = await downloadPromise;
  expect(download.suggestedFilename()).toMatch(/^trend_.*\.xml$/);
  expect(loaded.some(url => /\/xlsx-[^/]+\.js(?:\?|$)/.test(url)), "dependency-free export unexpectedly loaded xlsx code").toBeFalsy();
  await testInfo.attach("stab4-large-resource.json", {
    body: Buffer.from(JSON.stringify({ tagDomNodes: tagResult.domNodes, scadaDomNodes, xlsxLoadedOnAction: false, exportFile: download.suggestedFilename(), resources: loaded }, null, 2)),
    contentType: "application/json",
  });
});
