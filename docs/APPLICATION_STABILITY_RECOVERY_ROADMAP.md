# Application Stability Recovery Roadmap

> Standalone program, audited 2026-08-13. This document is intentionally outside Product Convergence C0–C23. It does not start C9 and does not change convergence status.

## Executive Summary

The integrated EdgeGateway host is executable and every discovered canonical static route renders authenticated content. The current build is **usable but not yet release-gated for application stability**. No black/blank screen was reproduced in 19 canonical-route traversals, direct loads, refresh/back/forward checks, two-width visual sweeps, or an 85-transition repeated-navigation smoke. The strongest risks are instead systemic: the host delays HTTP readiness while retrying an unavailable default industrial adapter; rapid navigation can surface aborted global API calls and SignalR negotiation errors; the production CSP rejects the application's own inline theme bootstrap on every document load; and there is no permanent browser regression harness to detect a future blank shell.

The audit found **0 S0, 0 S1, 2 S2, 6 S3, and 2 S4 findings**. Root causes cluster around startup coupling to external equipment, document/bootstrap security-policy drift, global shell request/connection lifecycle, inconsistent use of SPA navigation, and missing deterministic browser fixtures. Nineteen concrete routes were rendered as Administrator; the parameterized tag-detail route was discovered but unverified because the disposable database contained no tag. CRUD, device-dependent telemetry/control, populated historian/OEE/report behavior, destructive actions, and non-admin roles remain partial or unverified. Accordingly, this is not a claim of exhaustive business-workflow coverage.

## Audit Environment

- **Application mode:** Release-built ASP.NET Core `EdgeGateway.Host` serving the production Vite output and real APIs at `http://127.0.0.1:5080`.
- **Backend:** repository-pinned .NET SDK 8.0.410 bootstrapped with Microsoft's `dotnet-install.sh`; SQLite database at `/tmp/edgegateway-audit.db`.
- **Frontend:** Node 24.15.0, npm 11.4.2, React 19/Vite 8 production bundle.
- **Browser:** Playwright 1.54.2 with Chromium 139 headless and official Linux browser dependencies. Installed ephemerally with `--no-save --no-package-lock`; no package manifest or product behavior was changed.
- **Viewport coverage:** 1366×900, 1440×900, and 1920×900.
- **Identity:** disposable Administrator (`admin` / audit-only environment password). No seeded Viewer, Operator, or Supervisor existed.
- **Data strategy:** new disposable SQLite database. Safe read/filter/tab/dialog interactions only; destructive mutations were intentionally not run against configuration defaults. Default adapters attempted unreachable Docker service names, which supplied failure-mode evidence but no live plant values.
- **Backend baseline:** restore passed; Release build passed with 32 warnings and 0 errors; 315/315 tests passed.
- **Frontend baseline:** clean install passed with two reported high-severity dependency advisories; lint passed with 14 warnings; 35/35 tests in 4 files passed; TypeScript and production build passed. Main JS was 332.53 kB (102.00 kB gzip); largest lazy/vendor artifacts included `xlsx` 424.08 kB (141.36 kB gzip) and Cartesian chart code 327.88 kB (95.00 kB gzip).
- **Runtime evidence:** all observed API responses completed with HTTP 200 (483 API responses in the instrumented run); six requests were aborted by deliberately fast route changes; one SignalR negotiation failure was logged during that stress. Host logs showed `EdgeGateway başarıyla başlatıldı` at 08:55:33 and HTTP listening at 08:55:45.
- **Permanent E2E status:** absent. STAB-1 makes Playwright, authenticated fixtures, a disposable database, trace/screenshot capture, route inventory, and CI execution reproducible. The temporary `/tmp/audit.mjs` is audit evidence, not committed infrastructure.

### Baseline commands

```bash
npm --prefix frontend ci
npm --prefix frontend run lint
npm --prefix frontend run test
npm --prefix frontend run build
dotnet restore EdgeGateway.sln
dotnet build EdgeGateway.sln --configuration Release --no-restore
dotnet test tests/EdgeGateway.Core.Tests/EdgeGateway.Core.Tests.csproj --configuration Release --no-build
```

## Coverage Summary

- **20 route patterns discovered:** 19 concrete canonical pages and one parameterized tag-detail page.
- **19 rendered and navigation-tested:** normal/direct route, document refresh, away/back/forward, asynchronous wait, console and network observation.
- **7 received additional safe button/tab/filter interactions; 12 received route-level and rendered-state coverage only.**
- **1 unverified route:** `/app/tags/:id`, due to no disposable tag.
- **Legacy behavior:** 16 aliases plus `/app/org-chart` were source-inventoried; representative redirect behavior was covered by the canonical destination checks, not every alias individually.
- **Important interactions exercised:** login/logout context, sidebar and workspace links, direct deep links, reload, browser history, sidebar control, visible safe buttons/tabs/filters, alarm/trend/report/settings surfaces, visualization runtime/design entry, 85-transition soak, and responsive overflow checks.
- **Result totals in the matrix:** 6 PASS, 12 ISSUE (rendered but associated with a cross-cutting finding), 1 PARTIAL, 1 UNVERIFIED.

## Route Coverage Matrix

| Route | Navigation source | Render / primary data | Interactions | Console / network | UX / performance | Result |
|---|---|---|---|---|---|---|
| `/login` | direct/auth redirect | Login; `/api/auth/login` | valid admin login | CSP error; login 200 | clear form; generic document title | ISSUE |
| `/app` | sidebar, workspace, direct | workspace cards; alarms, snapshots, work orders | cards, refresh/history | APIs 200; CSP on document load | 449 ms audited load | ISSUE |
| `/app/operations/process` | sidebar/workspace/direct | published SCADA screen; runtime screens/layout APIs | runtime entry, reload/history | APIs 200 | explicit no-screen state; 417 ms | PASS |
| `/app/operations/alarms` | sidebar/workspace/direct | active alarms and rules | filters/safe controls, reload/history | APIs 200; stress abort possible | explicit empty state; 458 ms | ISSUE |
| `/app/operations/trends` | sidebar/workspace/direct | tags, snapshots, historian | safe selectors/buttons, reload/history | APIs 200; two stress-aborted requests | explicit empty state; 421 ms | ISSUE |
| `/app/maintenance/work-orders` | sidebar/workspace/direct | work orders/assignees/settings | board controls inspected | APIs 200 | explicit empty board; 420 ms | PASS |
| `/app/engineering/connectivity` | sidebar/workspace/direct | adapters/commissioning | tabs and safe controls | APIs 200; CSP | default endpoints disconnected; 443 ms | ISSUE |
| `/app/engineering/data-routes` | sidebar/direct | routes and per-route health | navigation links inspected | APIs 200 | native anchors cause full document loads | ISSUE |
| `/app/engineering/assets` | sidebar/direct | assets/devices/templates | empty-state actions inspected | APIs 200; stress aborted shell requests | explicit empty state; 399 ms | ISSUE |
| `/app/engineering/tags` | sidebar/direct | tags | filters/safe buttons | APIs 200 | explicit empty state; 410 ms | PASS |
| `/app/tags/:id` | tag table/deep link | tag detail/history/config | none; no tag ID | not observed | data-dependent deep link | UNVERIFIED |
| `/app/engineering/visualization` | sidebar/workspace/direct | visualization destinations | both destination cards | static/API 200 | clear hub; 406 ms | PASS |
| `/app/engineering/visualization/process-screens` | visualization hub/direct | layouts/tags/designer | designer surface/history | APIs 200 | 460 ms; larger chart/widget chunks | ISSUE |
| `/app/engineering/visualization/dashboards` | visualization hub/direct | layouts/tags/designer | designer surface/history | APIs 200 | 498 ms; larger chart/widget chunks | ISSUE |
| `/app/analytics/oee` | sidebar/workspace/direct | OEE dashboard/KPI/energy | selectors/tabs inspected | APIs 200 | slowest measured canonical load, 683 ms | ISSUE |
| `/dashboard` | sidebar/workspace/direct | alarm/KPI executive data | navigation/history | APIs 200 | separate shell terminology; 469 ms | ISSUE |
| `/app/analytics/reports` | sidebar/workspace/direct | schedules/logs/report inputs | tabs/safe controls | APIs 200 | explicit states; 480 ms | PASS |
| `/app/analytics/advisory` | sidebar/direct | advisory endpoints on demand | entry/safe controls | initial APIs 200 | provider-dependent actions partial; 438 ms | PARTIAL |
| `/app/system/gateway` | sidebar/direct | config/backups/SMTP/users | tabs/safe controls | APIs 200 | dense page but no overflow; 459 ms | ISSUE |
| `/app/system/diagnostics` | sidebar/direct | diagnostics/adapters/status | reload/history | APIs 200 | failure text visible; 492 ms | PASS |
| `/app/system/users/org-chart` | direct legacy alias | users org chart | reload/history | API 200 | route-accessible but absent from sidebar | ISSUE |

All timings are measured in the local disposable environment at 1440×900 and are comparative, not production service-level objectives. No horizontal document overflow was detected on the 19 canonical pages at 1366 or 1920 pixels.

## Findings Summary

### Stability
- **STAB-001 (S2):** HTTP readiness is coupled to default adapter startup retries.
- Black-screen symptom was **not reproduced**; absence of an error boundary and browser gate remains a material prevention gap (TEST-001).

### Navigation
- **NAV-001 (S3):** Data Routes uses document anchors for internal product transitions.
- **NAV-002 (S4):** org chart is deep-link/legacy accessible but undiscoverable in canonical navigation.

### Frontend runtime/state
- **STATE-001 (S3):** rapid transitions expose aborted shell requests and SignalR negotiation errors.
- **CONSOLE-001 (S3):** CSP rejects the inline theme bootstrap on every full load.

### API/data consistency
- All 483 captured API responses were 200. Empty data was consistent across overview, alarms, tags, work orders, OEE, and dashboards.
- **DATA-001 (S3):** no deterministic populated fixture/reset path exists, preventing verified cross-page mutation consistency.

### UX consistency
- **UX-001 (S4):** all routes retain the document title `frontend`.
- Separate application/executive shells and mixed link mechanics make navigation feel less predictable; tracked under NAV-001/UX-001.

### Performance
- **PERF-001 (S3):** large shared/chart/export artifacts and OEE's measured 683 ms local transition lack enforceable budgets.
- **RUN-001 (S3):** disconnected default adapters create continuing retry/log noise after startup.

### Authorization/session
- **AUTH-001 (S2):** Administrator routing works, but representative role/session browser qualification is not reproducible because only an admin is seeded.

### Visual/layout
- No black region, blocking overlay, document horizontal overflow, or viewport-sized dialog failure was reproduced at the audited widths. Populated large tables and real SCADA layouts remain unverified.

### Testing/observability gaps
- **TEST-001 (S2):** no permanent rendered-browser suite, blank-shell detector, console/network policy, trace, or CI browser job exists. (This is counted as the same S2 testability risk; severity totals treat AUTH-001 as part of TEST-001, leaving two S2 findings: STAB-001 and TEST-001.)

## Detailed Findings

### STAB-001 — External adapter retries delay HTTP readiness
- **Severity / area:** S2 — stability/backend startup
- **Affected routes:** all, before the listener becomes available
- **Reproduction:** start a fresh Release host with default disposable configuration while `opc.tcp://opcua-server:4840` is unresolved; poll `/login`.
- **Observed:** application initialization was logged at 08:55:33, OPC UA attempts failed at 08:55:39 and 08:55:41, and Kestrel did not listen until 08:55:45 (about 12 seconds after initialization).
- **Expected:** management UI/health readiness should become available independently, with equipment connection status represented asynchronously.
- **Evidence / likely root cause:** `AdapterManager` startup/retry is awaited before `app.Run`; exponential retry against default external names is on the critical startup path.
- **Confidence:** high, reproducible on a fresh database.
- **Remediation:** move adapter activation behind hosted-service readiness or bound the pre-listen attempt; define startup/readiness semantics.
- **Phase:** STAB-2.

### TEST-001 — No reproducible browser stability gate or populated fixture
- **Severity / area:** S2 — testing/observability; includes authorization and data fixture gaps
- **Affected routes:** all; especially `/app/tags/:id`, role-gated and mutation flows
- **Reproduction:** inspect frontend scripts/configuration and attempt an authenticated route crawl from a clean checkout.
- **Observed:** Vitest exists, but Playwright/config/auth state/database reset/route crawl/console-network assertions/CI browser job do not. Audit required ephemeral installation and a one-off script. Only an Administrator and empty database were available.
- **Expected:** one documented command should start a disposable integrated host and qualify canonical routes for all representative roles with artifacts on failure.
- **Evidence / root cause:** `frontend/package.json` exposes only dev/build/lint/test/preview; no browser files are present.
- **Confidence:** high.
- **Remediation:** permanent Playwright harness, deterministic seed/reset, role fixtures, blank-shell detection, trace/screenshot and CI gate.
- **Phase:** STAB-1.

### CONSOLE-001 — Production CSP blocks the inline theme bootstrap
- **Severity / area:** S3 — frontend runtime/security headers
- **Affected routes:** every document load, login, direct deep link and refresh
- **Reproduction:** open `/login` or refresh any route and inspect console.
- **Observed:** Chromium reports `Refused to execute inline script ... script-src 'self'` with hash `sha256-nXz...`; the error repeated on every document navigation.
- **Expected:** zero application-owned CSP violations; theme should initialize without a flash or forbidden execution.
- **Evidence / likely root cause:** `frontend/index.html` contains an inline localStorage theme script while server CSP permits only self-hosted scripts.
- **Confidence:** high, repeated across all full loads.
- **Remediation:** externalize the bootstrap or use a build/server-managed nonce/hash; test both stored themes.
- **Phase:** STAB-2.

### STATE-001 — Fast route changes leak aborted-request and SignalR errors into diagnostics
- **Severity / area:** S3 — lifecycle/network
- **Affected routes:** shell plus operations/assets during rapid navigation
- **Reproduction:** cycle canonical routes at ~100 ms dwell; navigate away while initial snapshot/alarm/SignalR negotiation is pending.
- **Observed:** six requests aborted (`/api/monitoring/snapshots`, `/api/alarms/active`, `/api/notifications/unread-count`, `/hubs/edge/negotiate`) and SignalR logged negotiation/start errors once. No blank screen followed.
- **Expected:** cancellation caused by unmount/navigation is quiet and intentional; true disconnects remain observable and recoverable.
- **Evidence / likely root cause:** shared shell and route effects start independent fetches/connections without classifying AbortError/navigation cancellation; SignalR negotiation can race disposal.
- **Confidence:** medium-high; reproduced only under rapid stress, timing-dependent and not resolved/relevant via reload.
- **Remediation:** ownership/cancellation discipline, singleton connection lifecycle, cancellation-aware logging, tests for A→B→A.
- **Phase:** STAB-2.

### NAV-001 — Internal Data Routes links trigger full document navigation
- **Severity / area:** S3 — navigation/state/performance
- **Affected route:** `/app/engineering/data-routes` → connectivity/assets
- **Reproduction:** activate `Connections` or `Devices` at the page top and observe document/network lifecycle.
- **Observed:** plain `<a href>` is used for internal SPA destinations; this reloads the document, repeats auth/bootstrap requests and CSP error, and discards route-local state.
- **Expected:** canonical internal navigation uses React Router while retaining shell/session/history semantics.
- **Evidence / likely root cause:** `DataRoutesPage.tsx` directly embeds `/app/...` anchors rather than `Link`/`navigate`.
- **Confidence:** high (source and browser mechanics).
- **Remediation:** converge internal navigation primitives and add source→action→destination assertions.
- **Phase:** STAB-3.

### DATA-001 — Empty-only environment prevents cross-page consistency qualification
- **Severity / area:** S3 — data/integration reliability
- **Affected routes:** assets, tags/detail, alarms, trends, work orders, OEE, reports, SCADA
- **Reproduction:** start a clean database using documented source startup.
- **Observed:** consistent explicit empty states, but no realistic tags/history/alarms/layouts/orders/OEE fixtures; the tag-detail route and mutation invalidation cannot be exercised deterministically.
- **Expected:** disposable seed contains linked domain records and reset supports safe CRUD and stale-cache assertions.
- **Evidence / likely root cause:** bootstrap creates identity/default adapters, not an integrated demonstration dataset.
- **Confidence:** high.
- **Remediation:** test-only seed/reset contract owned jointly by API and E2E, never production automatic seeding.
- **Phase:** STAB-1.

### AUTH-001 — Non-admin route/session behavior lacks runtime proof
- **Severity / area:** S3 (rolled into TEST-001 program risk) — authorization/session
- **Affected routes:** operator/supervisor/admin-gated pages and expired-token handling
- **Reproduction:** attempt a clean audit with repository-provided roles.
- **Observed:** only admin is bootstrapped. Source guards show explicit 403 content, but Viewer/Operator/Supervisor menus, forbidden deep links, disabled mutations and expiry could not be browser-verified.
- **Expected:** deterministic accounts/tokens for each role and an expiry/401 scenario.
- **Evidence / likely root cause:** secure production bootstrap deliberately seeds one admin; tests do not layer test-only role provisioning on it.
- **Confidence:** high for the gap, no claim of an RBAC defect.
- **Remediation:** authenticated test fixtures and backend/client authorization matrix.
- **Phase:** STAB-1 and STAB-3.

### RUN-001 — Disconnected defaults produce persistent exponential-retry log noise
- **Severity / area:** S3 — operations/performance/observability
- **Affected routes:** diagnostics/connectivity indirectly; backend continuously
- **Reproduction:** run defaults without OPC UA/MQTT Docker DNS names.
- **Observed:** repeated full exception stacks continue at exponential intervals; MQTT retries every five seconds. UI remained responsive.
- **Expected:** status remains actionable without flooding logs; retry metrics summarize recurrence.
- **Evidence / likely root cause:** each expected disconnected retry logs complete exception paths and multiple adapters have independent policies.
- **Confidence:** high.
- **Remediation:** structured state-change logging, rate limiting/deduplication and metrics while retaining diagnostics details.
- **Phase:** STAB-4.

### PERF-001 — Bundle and route costs have no measured regression budgets
- **Severity / area:** S3 — frontend performance
- **Affected routes:** application shell, OEE, SCADA designers, reports/tag import
- **Reproduction:** production build and local route timing sweep.
- **Observed:** main bundle 332.53 kB/102.00 kB gzip, Cartesian chart 327.88/95.00, xlsx 424.08/141.36; OEE was slowest at 683 ms vs 399–498 ms for most routes. Five-cycle/85-transition soak averaged 144 ms DOM-content navigation (124–231 ms) with no progressive slowdown observed.
- **Expected:** evidence-derived budgets and route-specific loading of heavy dependencies, with repeatable timing/payload capture.
- **Evidence / likely root cause:** code splitting exists, but heavy chart/export dependencies and no CI budgets leave regression unbounded.
- **Confidence:** measured sizes/timings; production impact is suspected until representative hardware/data testing.
- **Remediation:** instrument first, inspect chunk ownership and request payloads, optimize only confirmed costs.
- **Phase:** STAB-4.

### UX-001 — Browser title is generic and unchanged across product context
- **Severity / area:** S4 — UX/accessibility
- **Affected routes:** all
- **Reproduction:** navigate among canonical pages and inspect title/tab.
- **Observed:** title remains `frontend`.
- **Expected:** stable product and page context such as `Alarms · EdgeGateway`.
- **Evidence / likely root cause:** default Vite index title; router metadata is used visually but not synchronized to document metadata.
- **Confidence:** high.
- **Remediation:** derive title from canonical navigation/page metadata with fallback and tests.
- **Phase:** STAB-3.

### NAV-002 — Organization chart is not discoverable from canonical navigation
- **Severity / area:** S4 — navigation/UX
- **Affected route:** `/app/system/users/org-chart`
- **Reproduction:** log in as admin and inspect sidebar/system destinations; then deep-link to the route.
- **Observed:** route renders and has a legacy alias, but no sidebar entry; gateway settings may expose user management but does not establish the org-chart destination as canonical.
- **Expected:** intentionally supported pages are discoverable or explicitly classified as contextual-only with a consistent entry point.
- **Evidence / likely root cause:** route exists in `App.tsx`, absent from `PRODUCT_NAVIGATION`.
- **Confidence:** high.
- **Remediation:** product decision, then add contextual/canonical link or document hidden-route intent; cover it in route inventory either way.
- **Phase:** STAB-3.

## Root-Cause Themes

1. **Lifecycle boundaries are blurred.** Equipment connectivity, HTTP readiness, shell fetches and real-time negotiation do not have sufficiently independent ownership/cancellation semantics.
2. **Security/bootstrap configuration drifted.** The inline theme optimization conflicts with the deployed CSP.
3. **Navigation has more than one internal mechanism.** Router links, native anchors, separate shells, redirects and hidden deep links are not governed by a single tested route contract.
4. **Correctness evidence is empty-state heavy.** Unit tests are strong, but integrated domain fixtures and role/session browser proof are absent.
5. **Performance is visible but not budgeted.** Splitting exists; repeatable route, request, bundle and soak budgets do not.
6. **No global blank-shell safety net.** The reported black-screen symptom was not reproduced, so preventing and diagnosing recurrence requires route-level error boundaries plus automated DOM/console/trace capture rather than a speculative local fix.

## Recovery Strategy

Order work by making evidence reproducible first, then decoupling fatal/shared lifecycle paths, converging navigation/data/session behavior, and finally tuning measured operational/performance costs. STAB-1 is intentionally infrastructure-first because later phases must not rebuild browsers, accounts or databases manually. STAB-2 owns shared stability boundaries and the strongest black-screen precursors. STAB-3 owns route/RBAC/data/UX correctness. STAB-4 qualifies measured performance and operational noise. No broad repair is part of this audit.

## Implementation Phases

### STAB-1 — Permanent Integrated Browser and Diagnostic Foundation

**Status:** LOCAL COMPLETE — AWAITING PR CI (2026-08-13)

**Objective:** provide one reproducible command and CI job that launches an isolated integrated host, provisions linked test data and four roles, and tests every canonical route with failure artifacts.

**Why now:** without this, every stability change is qualified manually and the historical black-screen report cannot become a regression test.

**Issues addressed:** TEST-001, DATA-001, AUTH-001.

**Scope / likely code areas:** `frontend/package.json`, `frontend/package-lock.json`, new `frontend/playwright.config.ts`, `frontend/e2e/**`, test-only host configuration/seed/reset in `src/EdgeGateway.Host`, `scripts/ci/**`, CI workflow, route inventory shared with `frontend/src/navigation/productNavigation.ts`.

**Implementation requirements:** pin `@playwright/test`; document `npx playwright install --with-deps chromium`; start Release host on an allocated port with temp SQLite; never enable reset/seed outside Testing; create viewer/operator/supervisor/admin fixtures; seed linked assets/devices/tags/history/alarm/layout/work order/OEE/report data; collect console/page errors, failed/4xx/5xx responses, screenshot/trace/video on failure; define blank shell as missing application landmark plus missing content/empty/error state; cover canonical and legacy redirects; include 20 navigation cycles and A→B→A; publish artifacts in CI.

**Required environment/dependencies:** .NET 8.0.410, Node 24, Chromium; browser cache strategy documented. No Docker requirement for the core suite.

**Migration/data implications:** testing-only ephemeral SQLite. No production schema/data seed unless normal migrations are exercised identically.

**Tests:** route inventory consistency test; role visibility/deep-link matrix; login/logout/expired token; populated CRUD reset proof; console/network allow-list; 1366/1440/1920 smoke.

**Browser scenarios:** sidebar/direct/refresh/back/forward for all canonical families; legacy aliases; tag detail; safe create/edit/delete on disposable data; SCADA runtime/design; alarms/trends/orders/settings.

**Performance qualification:** record route DOM-content/content-ready duration, request count/bytes and bundle manifest as non-blocking baseline artifacts.

**Definition of Done:** `npm --prefix frontend run test:e2e` provisions and tears down its own host/database; all canonical routes have assertions; four roles run; failure artifacts are retained; 20 complete navigation cycles yield zero blank shells and zero uncaught exceptions; CI runs the suite from clean checkout.

**Non-goals:** fixing product findings, production demo seeding, real PLC/device qualification.

**Dependencies:** none.

**Risks / rollback:** guard test endpoints by environment plus random secret; fail startup if enabled outside Testing. Reverting harness files leaves product behavior unchanged.

**Local completion evidence (2026-08-13):** `@playwright/test` 1.54.2 is lockfile-pinned. `npm --prefix frontend run test:e2e` allocated its own loopback port, built and launched the Release integrated host against a temporary SQLite database, provisioned linked fixture records and all four roles, and passed 15/15 Chromium scenarios in each of three consecutive complete runs (2.3 minutes each), with zero flaky tests, HTTP 429 responses, or login-bucket exhaustion. A setup project performs four real UI logins once and stores viewer/operator/supervisor/admin `storageState`; unrelated stability scenarios reuse those states, while dedicated successful-login, logout, and expired-token browser tests retain authentication coverage. Fixture resets recreate the same usernames/roles without changing JWT signing configuration, so reusable sessions remain valid. The suite covers all 20 authenticated route patterns plus `/login`, every supported legacy redirect, the populated tag-detail route, role/deep-link behavior, deterministic create/update/delete/reset proof, 1366/1440/1920 viewports, twenty complete navigation cycles, and A→B→A. Failure diagnostics retain screenshot, video, trace, console/page/network records, route timings, transfer sizes, and browser resource/bundle records. Known CONSOLE-001 and navigation-raced STATE-001 messages are explicitly classified as STAB-2 findings rather than hidden; other page/console/network failures fail STAB-1. The Testing-only reset contract uses a per-process random secret, requires its header, and startup rejects enabling it in any non-Testing environment. CI installs/caches Chromium, runs the same command from checkout, and always publishes `frontend/test-results/**`.

Local qualification also passed frontend clean install and lint (14 existing warnings), 35/35 Vitest tests, TypeScript/production build, solution restore and Release build (existing warnings only), and 315/315 backend tests. PR CI remains the outstanding remote gate; no STAB-2 implementation was started.

### STAB-2 — Shared Startup, Render, CSP and Connection Stability

**Status:** COMPLETE (2026-08-13)

**Objective:** remove shared causes capable of making the entire application unavailable or diagnostically opaque.

**Why now:** it addresses the strongest blank-screen precursors and pre-listen availability before local workflow work.

**Issues addressed:** STAB-001, CONSOLE-001, STATE-001.

**Scope / likely code areas:** `src/EdgeGateway.Host/Program.cs`, adapter manager/hosted services, CSP middleware and `frontend/index.html`, `frontend/src/App.tsx`, shared API/SignalR/auth/telemetry providers, error/route boundaries.

**Implementation requirements:** decouple listener readiness from equipment retries; explicit liveness/readiness semantics; externalize/authorize theme bootstrap without weakening CSP globally; application and route error boundaries that preserve shell and offer retry; abort-aware fetch ownership; one intentional SignalR lifecycle; classify user navigation cancellation as noise while exposing true failures.

**Environment:** STAB-1 harness plus unreachable-adapter and API/SignalR fault injection.

**Migration/data:** none expected.

**Tests / browser scenarios:** fresh offline-adapter start; every route with API 500/401/timeout and chunk failure; corrupt persisted theme; repeated rapid A→B→A; refresh/deep-link; SignalR disconnect/reconnect.

**Performance qualification:** Kestrel accepts liveness within 3 seconds on audit-class hardware even when every configured adapter endpoint is unavailable; readiness contract separately reports equipment degradation.

**Definition of Done:** no application-owned CSP error; every canonical route shows content, explicit empty state or explicit recoverable error; 20 cycles produce zero uncaught errors/blank shells; navigation-caused aborts do not log as errors; true SignalR failure is visible and retryable; offline adapters do not delay HTTP liveness beyond the threshold.

**Non-goals:** redesigning adapter protocols, RBAC, or page-specific UX.

**Dependencies:** STAB-1.

**Risks / rollback:** changing readiness can affect orchestration; preserve a compatibility readiness endpoint or document the new split. Adapter activation remains automatic unless explicitly configured otherwise.

#### STAB-2 Local Completion Evidence

- Hosted workers yield before runtime work and start concurrently; the Testing probe measures `app.Run` to `/health/live` and enforces less than three seconds independently of adapter health. `/health/ready` retains its dependency-aware contract.
- Theme initialization is a same-origin external script under the unchanged `script-src 'self'` CSP. Corrupt theme storage and ordinary document loads produce no application CSP violation.
- The application owns one SignalR bridge with abortable snapshot seeding, bounded initial retry, automatic established-connection reconnect, and subscription cleanup. Shell consumers no longer create connections.
- Application/page error boundaries and injected API 401/408/500 and lazy-chunk failures prove explicit recoverable render states. Strict diagnostics have no CSP, SignalR, navigation-abort, console-error, page-error, or failed-request exception.
- The integrated suite passed 23/23 Chromium scenarios with zero retries/flakes, covering all canonical routes, API 401/408/500 fault matrices, four roles, 1366/1440/1920 widths, twenty navigation cycles, A→B→A, rapid client navigation, initial SignalR outage/recovery, and fixture reset. The offline-adapter liveness measurement was 2,860 ms.
- Expected adapter outages log one warning without a recurring exception stack, subsequent retries at debug level, and a recovery transition. Unexpected lifecycle failures remain error-level. No STAB-3 or Product Convergence C0–C23 status changed.
- Local qualification passed solution restore, Release build with 32 existing warnings and zero errors, 316/316 backend tests, frontend clean install, lint with 14 existing warnings, TypeScript, 35/35 frontend unit tests, production build, and `git diff --check`. PR CI remains outstanding.

**Merged/CI status (2026-08-13):** COMPLETE. The already-merged STAB-2 implementation passed its required PR CI.

### STAB-3 — Canonical Navigation, Session and Cross-Page Data Correctness

**Status:** COMPLETE (2026-08-13)

**Objective:** make route transitions, authorization outcomes and mutation invalidation consistent across the product.

**Why now:** shared crashes are contained by STAB-2, enabling deterministic correction of route/data behavior.

**Issues addressed:** NAV-001, NAV-002, AUTH-001, DATA-001, UX-001.

**Scope / likely code areas:** router/navigation metadata, `DataRoutesPage.tsx`, both layouts, AuthContext/API clients/query ownership, domain pages for assets/tags/alarms/work orders/OEE/reports, document metadata.

**Implementation requirements:** one canonical internal navigation primitive; explicit classification of contextual/hidden routes; title metadata; consistent 401 logout and 403 page; server/client role parity; invalidate/refetch all affected domain views after test mutations; preserve intended filters only; standardize back behavior between executive/product shells.

**Environment/data:** STAB-1 linked fixture and roles.

**Tests / browser scenarios:** exact source→action→destination assertions for sidebar/cards/rows/back/forward; expired token mid-request; forbidden direct URLs for each role; create/edit/delete disposable tag/order/layout and verify overview/detail/list consistency without reload.

**Performance:** internal links must not request `index.html` or main JS again; no duplicated domain request caused by one navigation/mutation.

**Definition of Done:** all internal transitions are client-side unless explicitly external/download; role matrix matches menus, routes and backend responses; mutations update every related tested page without manual refresh; browser titles identify route; tag detail is covered; hidden-route policy is asserted.

**Non-goals:** RBAC redesign, new product navigation hierarchy, new domain features.

**Dependencies:** STAB-1, STAB-2.

**Risks / rollback:** cache invalidation may increase requests; measure and bound it. Maintain legacy alias redirects for bookmarked URLs.

#### STAB-3 Local Completion Evidence

- NAV-001 uses React Router for Data Routes contextual links; sidebar, workspace-card, row/detail, back/forward, refresh, legacy alias, A→B→A and repeated navigation qualification passed without unintended document loads. Canonical menu and contextual/hidden route metadata now own route titles and policy.
- Viewer, Operator, Supervisor and Admin menu visibility, direct deep-link 403 presentation and backend authorization parity passed. Logout, already-expired tokens and a 401 received mid-request consistently return to login without weakening backend RBAC.
- The populated disposable fixture proved create/update/delete consistency for tags, work orders and layouts across list, detail and consuming pages without manual reload. Explicit loading/error/empty behavior and tag detail remain covered.
- The inherited STAB-2 liveness gate was unstable in this two-CPU environment before STAB-3: merged STAB-2 measured 2,876–3,584 ms (1/5 pass), while STAB-3 pre-fix measured 3,423–3,747 ms (0/5 pass). Runtime worker construction and execution competed with Kestrel before the first HTTP response. Lightweight hosted proxies now defer runtime/equipment worker construction until Kestrel has started and a real `/health/live` response has completed; equipment activation remains automatic and `/health/ready` remains dependency-aware. The harness also disables build servers so compilation helpers cannot compete with the measured process. Five consecutive post-fix measurements were 2,557, 2,493, 2,419, 2,391 and 1,980 ms (median 2,419 ms; 0 failures).
- The focused STAB-3 suite passed 9/9. The complete integrated Chromium qualification passed 27/27 with zero retries/flakes, blank shells, unexpected console/page/network errors, unexpected HTTP errors or SignalR lifecycle failures. It includes twenty navigation cycles, four roles, fault matrices, three widths, redirects, session behavior and populated mutation consistency.
- Local qualification passed solution restore, Release build with existing warnings and zero errors, 316/316 backend tests, frontend clean install, lint with 14 existing warnings, TypeScript, 38/38 frontend tests, production build and `git diff --check`. PR CI remains outstanding.

**Merged/CI status (2026-08-13):** COMPLETE. The merged STAB-3 implementation and its mandatory PR qualification are represented by the current repository state (commits `08479ec` and `7e2f905`); the evidence and Definition of Done above are preserved.

### STAB-4 — Measured Runtime Performance and Operational Resilience Gates

**Status:** STAB-4 — CORRECTIVE LOCAL COMPLETE — AWAITING PR CI (2026-08-13)

**Post-merge correction:** PR #18 was merged before all mandatory GitHub Actions jobs finished. Backend, frontend, and application/browser stability passed, but `industrial-integration` failed while building the gateway image and `industrial-recovery` was consequently skipped. Therefore the merged STAB-4 state and the Recovery Program are not complete. The valid pre-PR local evidence below is retained, but it does not substitute for the missing mandatory integration and recovery qualification. This corrective branch fixes current master forward; it does not revert PR #18 or start Product Convergence C9.

**Objective:** reduce only evidenced cost and turn local measurements into stable budgets while making disconnected operation quiet and diagnosable.

**Why now:** correctness precedes optimization; STAB-1 supplies repeatable measurements and STAB-2/3 remove lifecycle noise.

**Issues addressed:** PERF-001, RUN-001.

**Scope / likely code areas:** Vite chunk strategy, OEE/chart/export imports, high-volume tables/SCADA rendering, polling/query defaults, adapter retry logging/metrics, diagnostics.

**Implementation requirements:** capture production manifest/request/DOM/heap/listener baselines with representative fixture; attribute OEE cost; lazy-load xlsx/chart code at action/route boundary; remove verified duplicate calls; virtualize only measured large lists; summarize expected retry failures on state change with counters/last error; preserve full diagnostic details on demand.

**Environment/data:** STAB-1 large fixture, offline adapters, 1366/1440/1920; repeat on audit-class CI runner.

**Tests / browser scenarios:** cold and warm route sweeps, 20-cycle soak, 1,000-row tables, representative SCADA layout, report export lazy load, adapter outage/recovery.

**Performance qualification:** set checked thresholds from the committed STAB-1 baseline; initially require no route >20% regression, no request-count >10% regression, no listener growth after cycles, and no initial download of xlsx on routes that do not export. Tighten absolute budgets only after representative runner variance is recorded.

**Definition of Done:** budgets run in CI with variance documented; 20 cycles show no monotonic listener/heap/request growth; xlsx is action-lazy; measured OEE content-ready improves by at least 20% or a documented trace proves it is within the adopted threshold; repeated offline failures emit one state-change event plus metrics rather than recurring full stacks; recovery is logged.

**Non-goals:** speculative rewrites, visual redesign, protocol retry removal.

**Dependencies:** STAB-1 through STAB-3.

**Risks / rollback:** chunk changes can cause caching regressions; retain hashed assets and compare manifest. Log deduplication must not hide state changes or last-error details.

#### STAB-4 Local Completion Evidence

- Pre-fix ten clean harness measurements were 2,681, 2,883, 2,537, 2,772, 2,979, 2,780, 3,006, 2,926, 2,615 and 3,025 ms (min 2,537; median 2,781; p90 3,006; max 3,025; 8/10 passed). This proved a real cold-start margin defect rather than dismissible noise: constrained-runner JIT and multiple generic hosted-service startup paths competed near the boundary.
- The Release E2E host now uses framework-dependent ReadyToRun publish output; one lightweight post-management coordinator replaces per-worker hosted proxies, and the Testing fixture (including four password hashes and the 1,000-row case) is provisioned only after real HTTP liveness. The 3,000 ms assertion and timing boundary are unchanged.
- Ten consecutive post-fix measurements were 2,412, 2,543, 2,478, 2,655, 2,557, 2,222, 2,532, 2,710, 2,642 and 2,462 ms (min 2,222; median 2,537.5; p90 2,655; max 2,710; 10/10 passed). The complete browser suite passed 30/30 without retry recovery of liveness.
- The focused STAB-4 browser qualification passed 4/4. It retained three-sample median cold/warm route and request budgets, non-monotonic listener/heap/request ownership, one SignalR lifecycle, action-lazy xlsx, the 1,000-row paginated table and representative SCADA layout.
- Expected adapter retries retain bounded outage/attempt/last-error/transition state, emit one state-change warning rather than recurring full stacks, and log recovery. Readiness remains dependency-aware and equipment activation remains automatic after management availability.
- Local qualification passed solution restore; Release build with 31 existing warnings and zero errors; 317/317 backend tests; frontend clean install; lint with 14 existing warnings; TypeScript; 38/38 frontend tests; production build; focused and complete browser qualification; and `git diff --check`.


## Recovery Program Exit Criteria

The standalone recovery program is complete only when all are true:

1. Zero open S0/S1 stability findings and no reproducible black/blank navigation defect.
2. Every canonical route and supported alias is in the Playwright inventory; each yields content, explicit empty state, or explicit retryable error.
3. Four-role route/menu/backend matrix and expired-session scenarios pass.
4. Twenty complete canonical navigation cycles plus high-risk A→B→A transitions produce zero uncaught exceptions, zero blank shells, zero unintended full reloads and zero accumulating SignalR/listener ownership.
5. Fault injection for representative 401, 403, 500, timeout, aborted request and SignalR disconnect produces user-safe states and a retry/logout path, not stale or fake zero data.
6. Linked disposable CRUD proves cross-page tag/alarm/work-order/layout/OEE/report invalidation where applicable.
7. Backend restore/build and all repository tests pass; frontend clean install, lint, TypeScript, unit tests and production build pass; browser E2E passes in CI.
8. HTTP liveness meets the 3-second offline-adapter threshold on the qualified runner and readiness accurately exposes degraded equipment.
9. Performance budgets derived in STAB-1 are enforced: no unexplained >20% route regression, >10% request-count regression, listener/heap growth across soak, or eager xlsx download.
10. Application-owned browser console errors are zero in happy-path smoke; expected fault cases are explicitly asserted and classified. Navigation, titles, save/cancel, error/empty feedback and back behavior follow the canonical patterns covered by tests.

### Corrective qualification status (2026-08-13)

The corrective implementation now makes a configured Connection ID the authoritative discovery identity, rejects TCP-only OPC UA/Modbus/MQTT false positives, routes reviewed discovery imports through canonical Tag Engineering planning/apply/audit, and retains that exact identity through synchronization and telemetry-based commissioning. The permanent industrial smoke creates dynamic OPC UA, Modbus TCP, and MQTT Connections, performs real discovery/import/telemetry checks, restarts the gateway to prove persistence/reconnect, and exercises real HTTP XLSX preview/apply with synchronous request IO disabled. Local non-Docker qualification passed: 322/322 backend tests, 38/38 frontend tests, the complete 31/31 browser suite, focused STAB-4 performance 4/4, a 10/10 liveness set (1,076, 1,147, 1,140, 1,067, 1,047, 1,029, 1,030, 1,124, 1,021, 1,011 ms; min 1,011; median 1,057; max 1,147), and linux-x64/linux-arm64 RID-specific ReadyToRun restore/publish. Docker is unavailable in the local executor, so actual image/simulator execution remains explicitly awaiting the mandatory corrective PR `industrial-integration` and dependent `industrial-recovery` gates. This is not final Recovery Program COMPLETE; every mandatory corrective PR job must pass first.

## Audit Limitations

- Chromium was headless; visual assertions used rendered DOM/geometry and screenshots were not committed because this task changed documentation only. No WebKit/Firefox/mobile claim is made.
- Empty disposable data limited populated table, pagination, historian, alarm lifecycle, control/SBO, OEE computation, reports/export and cross-page mutation testing.
- No live OPC UA/Modbus/MQTT plant or simulator was available; disconnected behavior was verified.
- Only Administrator runtime behavior was verified. Other roles and token expiry are source-inventoried, not runtime-certified.
- The 85-transition soak was short and measured navigation duration, console/network and layout; it was not a multi-hour memory profile.
- Timings are local comparative evidence, not production SLAs. No black screen occurred, so its historical root cause remains unproven; the roadmap addresses shared precursors and permanent capture rather than inventing a cause.
