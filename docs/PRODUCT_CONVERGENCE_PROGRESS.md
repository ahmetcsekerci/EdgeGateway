# Product Convergence Progress

Updated: 2026-08-12

## C0 — Master Recovery & Convergence Audit

**COMPLETE**

Commit `62bb586b1f163417c8468364770fd63eaaa1ba41` was merged and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C0 verified baseline

- .NET SDK: 8.0.410.
- Restore: passed.
- Release build: passed with 0 errors; existing warnings remain.
- Backend tests: 244 passed, 0 failed, 0 skipped.
- Frontend dependency install: passed.
- Frontend lint: passed with no errors; pre-existing Fast Refresh and hook-analysis warnings remain.
- Frontend production build: passed.
- Migration coverage: empty database to latest schema and legacy `SyncStatus` upgrade passed; durable cursor, last error, and retry state are covered.
- Architecture/security coverage: ModuleCatalog/boundary, JWT/RBAC, control safety, OT-security, and secret-redaction tests passed as part of the complete suite.
- Docker Compose configuration and both required smoke jobs remain enabled in `.github/workflows/ci.yml`.

### C0 audit outputs

- `PRODUCT_CAPABILITY_MATRIX.md` records actual product integration depth and P16–P24 foundation status.
- `PRODUCT_CONVERGENCE_ADR.md` records the accepted convergence boundaries.
- The README distinguishes runtime workflows from incident, reliability, fleet, Operations Advisor, backup-validation, restore, and higher-level HA foundations.
- Store-and-forward is fail-closed, uses durable row IDs and explicit upstream ACKs, and persists restart-safe operational health without exposing target credentials.

## C1 — Product Information Architecture

**COMPLETE**

C1 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C1 delivered

- Replaced the flat technical sidebar with role-aware Operations, Engineering, Maintenance, Analytics, and System groups.
- Made `/app` a live Operational Overview with real connectivity, alarm, work-order, and gateway availability summaries.
- Introduced job-oriented canonical routes and one-way redirects for saved legacy URLs.
- Converged SCADA/executive terminology under Process, Visualization, and Management Dashboards without changing designer internals.
- Removed the organizational user hierarchy from primary plant navigation while retaining its authorized administrative route.
- Added consistent page context, active states, collapsed-sidebar tooltips, and narrow-screen-safe header behavior.
- Documented personas, route aliases, and the role visibility matrix in `PRODUCT_INFORMATION_ARCHITECTURE.md`.
- C2 was not started as part of C1.

### C1 verified baseline

- .NET restore and Release build: passed.
- Backend tests: 244 passed, 0 failed, 0 skipped.
- Frontend install, lint, TypeScript validation, and production build: passed; existing non-fatal organizational warnings remain.
- Legacy route aliases were structurally checked for duplicate sources, redirect chains, and loops.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

## C2 — Canonical Industrial Asset Model

**COMPLETE**

C2 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C2 delivered

- Added the persistent canonical `Site → IndustrialAsset → IndustrialDevice → Tag` backbone.
- Added flexible hierarchical Assets with stable IDs, extensible asset types, safe move/reparent behavior, and dependency-protected deletion.
- Kept `AdapterInstance`, `IndustrialDevice`, and `IndustrialAsset` as distinct product concepts.
- Extended the existing Tag model non-destructively with nullable `AssetId`, `DeviceId`, and extensible `SemanticRole`.
- Added persistent reusable Asset Templates with required/optional semantic roles, expected direction, unit, datatype, and completeness validation.
- Added nullable Asset association to Work Orders while preserving existing records.
- Added authorized Site, Asset, Device, and Asset Template API surfaces.
- Added Engineering → Asset Model workflows for Site/Asset engineering, hierarchy management, Device association, Template configuration, and Tag semantic mapping.
- Extended the existing Tags workflow with Asset, Device, and Semantic Role assignments.
- Added Asset operational detail using real Asset-scoped telemetry, alarm correlation, historian samples, Work Orders, Devices, and diagnostic Adapter context.
- Preserved existing pre-C2 Tags and other representative production data through additive SQLite migrations.
- Documented the canonical industrial model in `INDUSTRIAL_ASSET_MODEL.md`.

### C2 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C2 Release build: passed.
- Pre-C2 backend baseline: 244 passed, 0 failed, 0 skipped.
- Final C2 Release build: passed with 0 errors.
- Final backend suite: 247 passed, 0 failed, 0 skipped.
- Empty-database migration to latest schema: passed.
- Representative C1-to-C2 additive migration: passed.
- Existing Tags, SCADA layouts, users, and representative configuration survived migration.
- C2 industrial asset regression tests: passed.
- Frontend dependency install: passed.
- Frontend lint: passed with existing non-fatal Fast Refresh/hook-analysis warnings.
- TypeScript validation: passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

## C3 — Module Convergence

**COMPLETE**

C3 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C3 delivered

- Established `IEdgeModule` as the single runtime module contract.
- Made capability ownership, architectural plane, dependencies, source ownership, service registration, endpoint mapping, and hosted-service ownership explicit.
- Replaced the previous descriptive module catalog with an executable `ModuleCatalog`.
- Added validation for duplicate module IDs, missing ownership, self-dependencies, duplicate dependencies, missing dependencies, invalid dependency direction, and dependency cycles.
- Added deterministic topological module ordering.
- Explicitly composed 13 active runtime modules:
  - `platform`
  - `identity`
  - `assets`
  - `high-availability`
  - `connectivity`
  - `tags`
  - `historian`
  - `alarms`
  - `visualization`
  - `maintenance`
  - `analytics`
  - `ai-advisory`
  - `system`
- Moved product-specific DI registrations into their owning modules.
- Moved product endpoint registration into their owning modules while preserving existing public API routes.
- Assigned active hosted/background services to explicit owning modules.
- Reduced `Program.cs` from 882 to 480 lines while keeping cross-cutting Host responsibilities centralized.
- Preserved native ASP.NET Core JwtBearer/RBAC as the sole runtime authorization model.
- Preserved source-generated JSON/AOT behavior.
- Preserved the existing single-process/shared-SQLite modular-monolith architecture.
- Kept foundation-only Fleet, Operations Advisor, Incident, `BackupValidator`, support-bundle, configuration-package, and similar foundations outside active runtime composition.
- Added production application-composition smoke coverage.
- Documented the implemented module model and runtime dependency graph in `MODULE_ARCHITECTURE.md`.

### C3 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C3 restore and Release build: passed.
- Pre-C3 backend baseline: 247 passed, 0 failed, 0 skipped.
- Final C3 Release build: passed with 0 errors.
- Final backend suite: 252 passed, 0 failed, 0 skipped.
- Focused P3/P11 C3 architecture/composition suite: 13 passed, 0 failed, 0 skipped.
- Production composition smoke: passed.
- SignalR authorization metadata verification: passed.
- Migration/C2 regression suite: 4 passed, 0 failed, 0 skipped.
- Frontend clean install: passed.
- Frontend lint: passed with unchanged non-fatal Fast Refresh/hook-analysis warnings.
- TypeScript validation: passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

## Known non-blocking convergence debt

- Rendered navigation and browser-history behavior need future Playwright E2E coverage.
- The existing sidebar is collapsible and tablet-safe but does not yet provide a dedicated mobile drawer.
- Settings still combines gateway configuration, retention, backups, SMTP, approvals, and users; later domain phases can split these only when real destination workflows exist.
- The management dashboard retains its specialized layout while sharing canonical links back into the product.
- Incident destinations remain omitted until their runtime chains exist.
- `AlarmRule`/`AlarmInstance` and `ScadaAlarmRule`/`ScadaAlarmEvent` remain duplicated pending planned convergence.
- Several Core foundations are intentionally not registered as runtime product features.
- `BackupValidator` is not yet integrated into `BackupEndpoints`; staged restore remains absent.
- `OperationsAdvisor` overlaps existing AI services but is foundation-only.
- Fleet heartbeat/configuration contracts have no fleet-management runtime or UI.
- Deeper connectivity engineering remains deferred to C4.
- Full Tag Engineering 2.0 remains deferred to C5.
- Broader Incident and maintenance convergence remains deferred to C11.
- Browser-rendered module/route E2E coverage remains a future test-harness improvement; C3 composition smoke tests exercise production registration and endpoint metadata without industrial simulators.
