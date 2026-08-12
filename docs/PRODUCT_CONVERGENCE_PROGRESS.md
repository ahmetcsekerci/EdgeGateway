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

## C4 — Gateway Connectivity Model

**COMPLETE**

C4 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C4 delivered

- Established an explicit distinction between Southbound Connections and Northbound Data Routes.
- Preserved existing `AdapterInstance` persistence for installation compatibility while exposing it canonically as the Southbound Connection model.
- Kept `AdapterInstance`, `IndustrialDevice`, `IndustrialAsset`, `Tag`, and Northbound Data Route as distinct concepts.
- Preserved and integrated the real southbound runtime paths for OPC UA, Modbus TCP, Modbus RTU, MQTT Subscriber, and the documented scalar Sparkplug B profile.
- Added a protocol-neutral normalized telemetry contract containing Tag identity, value, quality, gateway/source timestamps, protocol/source information, Connection identity, and optional IndustrialDevice identity.
- Established a common Connection health vocabulary: `Unknown`, `Healthy`, `Degraded`, `Faulted`, and `Disabled`.
- Added persistent Northbound Data Routes for HTTP, MQTT, and Sparkplug B.
- Added explicit Route selectors by Tag, Device, Asset, or Semantic Role and route-local external mappings.
- Integrated the existing durable HTTP Store-and-Forward implementation into the canonical Northbound Route model without weakening explicit ACK semantics.
- Preserved fail-closed HTTP cursor advancement: HTTP success alone does not advance durable progress without the expected explicit row ACK.
- Added a real MQTT Northbound publisher with TLS, credentials, QoS, retain policy, topic mapping, selection, and historian-backed progress.
- Added a real Sparkplug B protobuf Northbound publisher using NDATA rather than JSON labelled as Sparkplug.
- Explicitly limited the current Sparkplug Northbound profile to scalar Double NDATA and avoided broader Tahu/conformance claims.
- Added bounded historian-backed delivery behavior instead of unbounded in-memory queues.
- Added per-Route health including backlog, oldest pending age, last success/error, retry state, delivered/failed/rejected/dead-letter counters, and redacted destination identity.
- Added Route-level retry/error classification and poison/dead-letter accounting.
- Isolated Route failures from Southbound acquisition, Historian, Alarms, SCADA, and unrelated Routes.
- Ensured Northbound Routes remain outbound telemetry-only and do not bypass `TagWriteService`, control authorization, SBO, interlocks, fencing, or audit.
- Added `/api/connectivity/connections` and Connection health surfaces while preserving existing `/api/adapters` compatibility.
- Added authorized `/api/data-routes` CRUD, health, and destination-test surfaces.
- Added Engineering Data Routes workflows with explicit separation between Connections, Devices, and Data Routes.
- Added route selection, mapping, delivery configuration, enable/disable, delete, health, backlog, counters, and destination testing in the engineering UI.
- Integrated Connectivity and Data Route runtime ownership through the existing C3 `IEdgeModule`/`ModuleCatalog` architecture.
- Added additive `data_routes` persistence while preserving existing synchronization state.
- Evaluated OPC UA Server support and intentionally deferred it because the current product lacks a production server address-space model, server certificate lifecycle, authorization/audit integration, and conformance harness.
- Evaluated Siemens S7/S7+ and intentionally deferred implementation because licensing, S7+ security semantics, PLC-family qualification, simulator evidence, and certification implications are not sufficiently resolved.
- Documented the implemented model and exact protocol maturity in `GATEWAY_CONNECTIVITY_MODEL.md`.

### C4 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C4 Release build: passed with 0 errors.
- Pre-C4 backend baseline: 252 passed, 0 failed, 0 skipped.
- Final C4 Release build: passed with 0 errors.
- Final backend suite: 257 passed, 0 failed, 0 skipped.
- Focused C4 connectivity/store-and-forward/Sparkplug/C3 architecture suite: 14 passed, 0 failed, 0 skipped.
- Empty-database migration to latest schema: passed.
- Representative C3-to-C4 additive migration: passed.
- Existing synchronization state and prior product data were preserved.
- Frontend clean install: passed.
- Frontend lint: passed with existing non-fatal warnings.
- TypeScript validation: passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

### C4 supported connectivity profile

#### Southbound

- OPC UA Client — active runtime support.
- Modbus TCP — active runtime support.
- Modbus RTU — active runtime support; physical hardware qualification remains separate from software/CI qualification.
- MQTT Subscriber — active runtime support.
- Sparkplug B Subscriber — active runtime support for the documented current profile.

#### Northbound

- HTTP Store-and-Forward — active, durable, explicit ACK-validated delivery.
- MQTT Publisher — active runtime support with historian-backed progress.
- Sparkplug B Publisher — active runtime support for scalar Double NDATA.
- OPC UA Server — evaluated and intentionally not exposed yet.
- Siemens S7/S7+ — evaluated and intentionally not supported yet.

## C5 — Tag Engineering 2.0

**COMPLETE**

C5 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C5 delivered

- Kept `TagDefinition` as the single canonical Tag model.
- Added canonical engineering paths derived from the current Asset hierarchy and Tag name while preserving stable Tag identity.
- Added reusable Scan Classes with polling and event-driven semantics.
- Migrated legacy `ScanRateMs` behavior deterministically into the reusable Scan Class model.
- Added reusable Historian Policies with `None`, `OnChange`, `Periodic`, and `Always` engineering intent.
- Extended the existing C2 Asset Template model for reusable Tag engineering rather than creating a disconnected UDT system.
- Added deterministic Asset Template instantiation based on Asset, Template, and Semantic Role.
- Added protocol-specific per-instance address bindings without embedding concrete protocol addresses inside generic templates.
- Added professional bulk Tag engineering for safe shared fields.
- Centralized Tag validation across manual, bulk, CSV, XLSX, and template-instantiation workflows.
- Added deterministic CSV import/export using a documented shared schema.
- Added bounded XLSX import/export using ClosedXML without Office automation or formula/macro execution.
- Routed CSV and XLSX through one shared canonical parse/normalize/validate/plan/apply pipeline.
- Added dry-run planning with `Create`, `Update`, `Unchanged`, `Conflict`, and `Invalid` classifications.
- Added field-level differences and `CanApply` validation before mutations.
- Added reviewed transactional apply so Tag changes, revision records, and batch audit either commit together or roll back together.
- Added plan fingerprints to prevent mutation between preview and apply.
- Added immutable Tag engineering batch and per-Tag configuration revision records.
- Added centralized protocol-aware configuration validation for OPC UA, Modbus, MQTT, Sparkplug, and calculated Tags.
- Preserved calculated Tag semantics: no physical Connection/address requirement, non-writable, and compatible with Asset/SemanticRole/Historian context.
- Added dependency-aware Tag deletion with `409 Conflict` instead of silent cascading.
- Added impact analysis covering Alarm, SCADA, calculated expression, and C4 Data Route references.
- Added server-side search/filter/pagination with bounded page sizes and filters for Asset, Device, Connection, Protocol, Semantic Role, Enabled, Writable, Scan Class, and Historian Policy.
- Upgraded Engineering → Tags with professional import/export, bulk preview/apply, Asset Template preview, row-level validation, and field-diff workflows.
- Preserved C2 Asset/Device/SemanticRole integration.
- Preserved C4 Southbound Connection and Northbound Data Route relationships.
- Kept Tag engineering owned by the canonical C3 `tags` module.
- Added `TAG_ENGINEERING.md` documenting the implemented engineering model and workflow.

### C5 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C5 Release build: passed.
- Pre-C5 backend baseline: 257 passed, 0 failed, 0 skipped.
- Final C5 Release build: passed with 0 errors.
- Final backend suite: 268 passed, 0 failed, 0 skipped.
- Direct C5 focused suite: 11 passed, 0 failed, 0 skipped.
- Combined C2/C3/C4/C5/RBAC/migration qualification: 77 passed, 0 failed, 0 skipped.
- Empty-database migration to latest schema: passed.
- Representative existing-database upgrade to C5: passed.
- Legacy Tags were preserved.
- Legacy Scan Rate behavior migrated deterministically.
- C5 additive Scan Class, Historian Policy, engineering batch, revision, index, and default structures migrated successfully.
- CSV dry-run/import/export qualification: passed.
- XLSX dry-run/import/export qualification: passed.
- CSV/XLSX shared-pipeline qualification: passed.
- Transaction/rollback qualification: passed.
- Template deterministic re-run qualification: passed.
- Data Route deletion-protection qualification: passed.
- 1,000-Tag engineering plan qualification: passed.
- Frontend clean dependency installation: passed.
- Frontend lint: passed with existing non-fatal Fast Refresh/hook warnings.
- TypeScript validation: passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

### C5 engineering guarantees

- CSV and XLSX use the same canonical planning/apply pipeline.
- Dry-run does not mutate persistence.
- Bulk/import apply uses SQLite transactional boundaries.
- Failed mandatory apply operations roll back as one configuration operation.
- Preview/apply fingerprinting detects post-preview change/tampering.
- Tag deletion does not silently cascade through dependent product configuration.
- Stable Tag identity is independent from mutable engineering path.
- Semantic Roles remain extensible strings rather than a closed enum.
- C4 Data Route Tag references participate in impact analysis.
- Spreadsheet imports are treated as untrusted data and are bounded by size/row limits.

## C6 — SCADA Engineering Studio 2.0

**LOCAL COMPLETE — AWAITING PR CI**

- C6 commit: `C6: professionalize SCADA engineering studio` (this changeset).
- Bootstrap: official .NET installer succeeded; SDK 8.0.410 verified.
- Pre-C6 baseline: Release build passed; 268 backend tests passed, 0 failed, 0 skipped; frontend clean install/lint/TypeScript/build passed.
- Final backend: Release build passed; 275 passed, 0 failed, 0 skipped. Focused C6 lifecycle suite: 7 passed; combined C6/RBAC/AOT/module qualification: 63 passed.
- Migration: empty database and representative C5 legacy SCADA layout upgrades passed, retaining the legacy row and creating its initial Published revision.
- Frontend: clean install, lint (existing warnings only), standalone TypeScript, production build and 8 deterministic editor tests passed.
- Lifecycle: Draft/Validated/Published, authoritative validation, atomic publish, immutable revision history, failed-publish isolation and rollback are implemented; runtime endpoints expose Published only.
- Templates/bindings: versioned Symbol and Faceplate Templates, Asset/SemanticRole resolution with concrete Tag rebinding, direct Tag binding and safe control boundaries are implemented.
- Editor: usable multi-select, all align/distribute modes, group/ungroup, multi-move, lock/hide, Layers, z-order, grid/snap, zoom/pan, custom resolution, copy/paste/duplicate and bounded undo/redo are implemented.
- Non-blocking debt: smart guides remain lightweight grid/edge aids; browser E2E remains future qualification. No mandatory C6 gap is known.
- Awaiting external PR gates: GitHub Actions backend/frontend plus industrial protocol integration and recovery/failure smoke.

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
- Broader Incident and maintenance convergence remains deferred to C11.
- Browser-rendered module/route/Tag-engineering E2E coverage remains a future test-harness improvement.
- Physical Modbus RTU hardware qualification remains outside software-only CI qualification.
- Broader Sparkplug B dataset, template, property, and conformance coverage beyond the documented scalar profile remains future protocol maturity work.
- OPC UA Server remains intentionally deferred until a production-grade address-space, certificate, authorization/audit, and conformance model exists.
- Siemens S7/S7+ remains intentionally deferred pending a production-responsible implementation and qualification path.
- Live connectivity validation of imported/generated Tag configurations remains part of C15 commissioning scope.
- Full Historian storage-policy execution and retention semantics remain part of C9 Historian 2.0.
- Two existing frontend npm dependency advisories remain to be addressed during later security/release hardening.
