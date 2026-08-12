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

**COMPLETE**

C6 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C6 delivered

- Introduced stable SCADA Screen identities with explicit target resolution and lifecycle metadata.
- Added explicit `Draft → Validated → Published` engineering lifecycle.
- Separated Draft and Published revision pointers.
- Made backend validation authoritative for publication.
- Added atomic publication so the prior live revision remains active if publication fails.
- Added immutable revision fingerprints and persistent revision history.
- Added rollback by creating a new auditable publication from a prior revision rather than destroying history.
- Added Published-only runtime APIs under `/api/scada/runtime/screens`.
- Added separate authorized engineering APIs for Draft editing, validation, publication, rollback, templates, and package operations.
- Migrated existing legacy SCADA layouts deterministically to an initial Published revision while retaining legacy rows.
- Added versioned Symbol Templates with stable identity, semantic-role configuration, explicit publication, and pinned placed instances.
- Added versioned Asset-centric Faceplate Templates.
- Added Faceplate Instances that store Asset/Template relationships and pinned revisions rather than raw PLC addresses.
- Added canonical `AssetId + SemanticRole` binding while preserving direct `TagId` binding for simple cases.
- Added runtime SemanticRole rebinding so published semantic engineering documents resolve the current canonical Tag without rewriting the stored document.
- Added declarative dynamic properties for visibility, state/fill, text, rotation, opacity, formatting, quality fallback, and configurable multi-state behavior without arbitrary JavaScript.
- Preserved existing Alarm, Historian Trend, and SBO-protected control widgets.
- Kept Faceplate and control commands on authenticated server-side control paths without direct protocol-adapter access.
- Added professional multi-selection with additive selection and shared movement/actions.
- Added all six align operations and horizontal/vertical distribution.
- Added logical grouping and ungrouping with preserved child geometry.
- Added lock/hide behavior and synchronized Layers tree management.
- Added z-order operations: bring forward, send backward, bring to front, and send to back.
- Added configurable grid/snap behavior.
- Added transform-aware zoom and pan.
- Added bounded custom canvas dimensions with a default 1920×1080 target.
- Added copy/paste/duplicate with deterministic ID regeneration.
- Hardened undo/redo across C6 editor operations and bounded history to 50 entries.
- Retained and organized the generic industrial symbol library without proprietary Siemens/Schneider/AVEVA assets.
- Added backend validation for names, resolution, JSON size/depth, IDs, geometry, Tag bindings, Asset/SemanticRole bindings, SVG safety, navigation targets, and control bindings.
- Added deterministic `EdgeGateway.Scada` format-version-1 import/export with compatibility validation, dry-run, conflict reporting, bounded parsing, and non-executable content rules.
- Preserved the canonical C2/C5 Asset/Tag/SemanticRole model.
- Preserved C3 visualization-module ownership.
- Preserved C4 protocol separation by preventing SCADA documents from binding directly to Connections, Adapters, or raw protocol addresses.
- Added `SCADA_ENGINEERING_STUDIO.md` documenting the implemented Studio and lifecycle.

### C6 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C6 Release build: passed with 0 errors.
- Pre-C6 backend baseline: 268 passed, 0 failed, 0 skipped.
- Final C6 Release build: passed with 0 errors.
- Final complete backend suite: 275 passed, 0 failed, 0 skipped.
- Focused C6 lifecycle/backend suite: 7 passed, 0 failed, 0 skipped.
- Combined C6/RBAC/AOT/module qualification: 63 passed, 0 failed, 0 skipped.
- Editor deterministic logic suite: 8 passed.
- Empty-database migration to latest schema: passed.
- Representative C5 SCADA layout to C6 migration: passed.
- Legacy SCADA row preservation: passed.
- Initial Published revision creation for legacy layouts: passed.
- Draft/runtime isolation qualification: passed.
- Publish validation and failed-publish isolation: passed.
- Rollback/revision-history qualification: passed.
- Symbol Template versioning qualification: passed.
- Faceplate Template and Asset/SemanticRole binding qualification: passed.
- Runtime Published-only API qualification: passed.
- Frontend clean dependency installation: passed.
- Frontend lint: passed with existing non-fatal Fast Refresh/hook-analysis warnings.
- TypeScript validation: passed.
- Frontend Vitest suite: 8 passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

### C6 engineering guarantees

- Saving or validating Draft configuration does not alter operator runtime.
- Runtime consumes Published revisions only.
- Failed publication leaves the prior Published revision active.
- Rollback is auditable and preserves revision history.
- Published Symbol/Faceplate instances are pinned to deterministic template revisions.
- Later template Draft changes do not silently mutate live runtime configuration.
- Asset/SemanticRole bindings resolve against the current canonical Tag model.
- Direct Tag binding remains available where appropriate.
- Preview is explicitly non-live and non-interactive for control.
- SCADA/Faceplate controls never write directly to protocol adapters.
- No proprietary vendor graphics were introduced.

## C7 — Operator SCADA Runtime

**LOCAL COMPLETE — AWAITING PR CI**

C7 is delivered by the final `C7: professionalize operator SCADA runtime` commit on the current branch. Bootstrap installed and verified .NET SDK 8.0.410. The clean pre-C7 baseline was 275 backend tests and 8 frontend tests, with restore, Release build, lint, TypeScript, and frontend build green.

Final local qualification: 279 backend tests passed (0 failed, 0 skipped), including 4 focused C7 runtime tests; 24 frontend tests passed across 2 files. Published-only lifecycle tests cover Draft/Validated isolation, atomic publish/failure behavior, direct and semantic snapshot resolution, rebinding, and unavailable containment. Runtime adds a batched initial snapshot, timestamp-monotonic snapshot/live ordering, authenticated existing SignalR reconnect, honest quality/stale/last-known semantics, scoped subscription cleanup, and deterministic 100/500-widget dispatch qualification. Existing pinned Faceplate templates, Alarm/Historian context, SBO/auth/writable/interlock/HA/audit control path, confirmation feedback, fullscreen/letterbox fit, widget error isolation, and C3 visualization ownership are preserved.

Non-blocking debt is limited to browser-driven E2E and Docker-backed restart/protocol evidence. Mandatory external PR gates remain GitHub Actions backend, frontend, industrial protocol integration smoke, and industrial recovery/failure smoke. C7 is not marked COMPLETE until those gates pass.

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
- Browser-rendered module/route/Tag-engineering/SCADA Studio E2E coverage remains a future test-harness improvement.
- Physical Modbus RTU hardware qualification remains outside software-only CI qualification.
- Broader Sparkplug B dataset, template, property, and conformance coverage beyond the documented scalar profile remains future protocol maturity work.
- OPC UA Server remains intentionally deferred until a production-grade address-space, certificate, authorization/audit, and conformance model exists.
- Siemens S7/S7+ remains intentionally deferred pending a production-responsible implementation and qualification path.
- Live connectivity validation of imported/generated Tag configurations remains part of C15 commissioning scope.
- Full Historian storage-policy execution and retention semantics remain part of C9 Historian 2.0.
- Two existing frontend npm dependency advisories remain to be addressed during later security/release hardening.
- C6 smart guides remain lightweight rather than CAD-grade constraints.
- C6 group resize does not proportionally scale child geometry.
- C6 SCADA package imports reject conflicting objects rather than providing an interactive merge workflow.


## C7 — Operator SCADA Runtime

**COMPLETE**

C7 was merged into `master` and all mandatory GitHub Actions gates passed:

- GitHub Actions backend;
- GitHub Actions frontend;
- industrial protocol integration smoke;
- industrial recovery/failure smoke.

### C7 delivered

- Added a viewer-authorized Published-only SCADA runtime service.
- Preserved the C6 invariant that Draft, Validated-only, Symbol Template Draft, and Faceplate Template Draft state never becomes operator runtime configuration.
- Added immutable Published screen metadata and batched current-value snapshots.
- Added `/api/scada/runtime/screens/{id}/snapshot` alongside the existing Published runtime endpoints.
- Kept runtime APIs under the canonical C3 visualization module with Viewer authorization.
- Added runtime resolution for both direct `TagId` bindings and canonical `AssetId + SemanticRole` bindings.
- Added semantic rebinding so runtime follows the current enabled canonical Tag associated with an Asset/SemanticRole without rewriting the Published SCADA document.
- Added batched initial snapshot hydration so screens do not remain empty while waiting for the next live telemetry event.
- Added timestamp-monotonic snapshot/live merging so an older REST snapshot cannot overwrite a newer SignalR update.
- Preserved the existing authenticated SignalR transport as the canonical live-data path.
- Hardened scoped runtime subscriptions and deterministic listener cleanup.
- Added explicit cleanup for screen navigation and Faceplate open/close lifecycle.
- Added runtime quality handling for `Good`, `Uncertain`, `Bad`, `Stale`, and `Unavailable`.
- Preserved last-known values during live-transport loss while clearly treating them as stale/untrusted rather than current/good data.
- Contained unresolved Tags, missing semantic bindings, and malformed widgets without fabricating zeroes or crashing the entire screen.
- Preserved pinned Published Faceplate Template revisions.
- Preserved Asset-centric Faceplate behavior and current Alarm/Historian context.
- Preserved existing authenticated SBO/select-write control flow, writable checks, interlocks, HA fencing, audit, and backend-result feedback.
- Kept SCADA runtime controls isolated from AdapterInstances and raw PLC addresses.
- Added deterministic operator screen fitting with aspect-ratio preservation and letterboxing.
- Preserved fullscreen runtime behavior while removing Engineering grid presentation from the operator canvas.
- Defined safe revision-change behavior: an already-running screen does not unexpectedly hot-swap when a newer Published revision becomes available; the newer revision becomes active on controlled reload/subsequent load.
- Preserved widget-level error isolation so individual runtime failures do not destroy the entire process screen.
- Added deterministic 100- and 500-widget update-dispatch qualification.
- Added `SCADA_OPERATOR_RUNTIME.md` documenting the implemented operator-runtime model.

### C7 verified baseline

- .NET SDK 8.0.410: verified.
- Pre-C7 Release build: passed.
- Pre-C7 backend baseline: 275 passed, 0 failed, 0 skipped.
- Pre-C7 frontend suite: 8 passed.
- Pre-C7 frontend lint: passed.
- Pre-C7 TypeScript validation: passed.
- Pre-C7 frontend production build: passed.
- Final C7 Release build: passed.
- Final complete backend suite: 279 passed, 0 failed, 0 skipped.
- Focused C7 runtime backend suite: 4 passed, 0 failed, 0 skipped.
- Final frontend suite: 24 passed across 2 files.
- Focused frontend runtime suite: 16 passed.
- Published-only runtime qualification: passed.
- Draft/Validated runtime-isolation qualification: passed.
- Failed-publication isolation qualification: passed.
- Initial snapshot qualification: passed.
- Snapshot/live timestamp-ordering qualification: passed.
- Direct Tag binding qualification: passed.
- Asset/SemanticRole binding and semantic rebinding qualification: passed.
- Unresolved-binding containment qualification: passed.
- Good/Uncertain/Bad/Stale/Unavailable quality qualification: passed.
- Last-known disconnected-state qualification: passed.
- A → B → A subscription-cleanup qualification: passed.
- Faceplate subscription-cleanup qualification: passed.
- 100-widget runtime dispatch qualification: passed.
- 500-widget runtime dispatch qualification: passed.
- Aspect-preserving runtime fit qualification: passed.
- Frontend lint: passed with existing non-fatal hook/Fast Refresh warnings.
- TypeScript validation: passed.
- Frontend production build: passed.
- `git diff --check`: passed.
- GitHub Actions backend: passed.
- GitHub Actions frontend: passed.
- Industrial protocol integration smoke: passed.
- Industrial recovery/failure smoke: passed.

### C7 runtime guarantees

- Operator runtime consumes Published configuration only.
- Draft save/validation never changes the active operator revision.
- Failed publication leaves the previous Published revision active.
- Initial screen values are loaded through a batched snapshot rather than one request per widget.
- Older snapshot values cannot overwrite newer live telemetry.
- Runtime continues using the canonical authenticated SignalR live-data path.
- Connection loss does not make last-known values appear fresh/good.
- Runtime recovers through the existing SignalR reconnect path without requiring normal manual reload.
- Screen and Faceplate subscription lifecycles are explicitly cleaned up.
- Direct Tag and Asset/SemanticRole bindings share the canonical Tag model.
- Semantic bindings survive concrete Tag rebinding.
- Published Faceplates remain pinned to deterministic template revisions.
- Runtime controls remain on the authenticated backend SBO/write path.
- Command acceptance is not treated as proof that the physical process reached the commanded value; actual feedback remains live telemetry.
- Runtime never writes directly to protocol adapters or raw PLC addresses.
- A malformed or unresolved widget is contained rather than crashing the entire process screen.

## Known non-blocking convergence debt

- Rendered navigation and browser-history behavior need future Playwright E2E coverage.
- The existing sidebar is collapsible and tablet-safe but does not yet provide a dedicated mobile drawer.
- Settings still combines gateway configuration, retention, backups, SMTP, approvals, and users; later domain phases can split these only when real destination workflows exist.
- The management dashboard retains its specialized layout while sharing canonical links back into the product.
- Incident destinations remain omitted until their runtime chains exist.
- `AlarmRule`/`AlarmInstance` and `ScadaAlarmRule`/`ScadaAlarmEvent` remain duplicated pending C8 convergence.
- Several Core foundations are intentionally not registered as runtime product features.
- `BackupValidator` is not yet integrated into `BackupEndpoints`; staged restore remains absent.
- `OperationsAdvisor` overlaps existing AI services but is foundation-only.
- Fleet heartbeat/configuration contracts have no fleet-management runtime or UI.
- Broader Incident and maintenance convergence remains deferred to C11.
- Browser-rendered module/route/Tag-engineering/SCADA Studio/operator-runtime E2E coverage remains a future test-harness improvement.
- Physical Modbus RTU hardware qualification remains outside software-only CI qualification.
- Broader Sparkplug B dataset, template, property, and conformance coverage beyond the documented scalar profile remains future protocol maturity work.
- OPC UA Server remains intentionally deferred until a production-grade address-space, certificate, authorization/audit, and conformance model exists.
- Siemens S7/S7+ remains intentionally deferred pending a production-responsible implementation and qualification path.
- Live connectivity validation of imported/generated Tag configurations remains part of C15 commissioning scope.
- Full Historian storage-policy execution and retention semantics remain part of C9 Historian 2.0.
- Two existing frontend npm dependency advisories remain to be addressed during later security/release hardening.
- C6 smart guides remain lightweight rather than CAD-grade constraints.
- C6 group resize does not proportionally scale child geometry.
- C6 SCADA package imports reject conflicting objects rather than providing an interactive merge workflow.
- Browser-driven full operator interaction E2E remains future qualification; C7 currently has deterministic backend and Vitest runtime coverage plus mandatory industrial CI.

## C8 — Single Professional Alarm Domain

**C8 — LOCAL COMPLETE — AWAITING PR CI**

Follow-up commit `ce79f82` after architectural baseline `b6e8ba4` closes the mandatory C8 gaps: the canonical evaluator now has deterministic lifecycle, inclusive High/Low hysteresis, DelayOn/DelayOff, quality, duplicate/restart, acknowledgement race, shelf/expiry, suppression, immutable activation snapshot, Asset/SemanticRole rebinding, archive safety, ownership, API/RBAC, scale, migration and client reconciliation coverage. `alarm_rules` / `alarm_events` remain the sole runtime truth; the legacy engine and escalation writer remain unregistered.

- Bootstrap: Microsoft .NET SDK 8.0.410 verified.
- Final Release build: passed (0 errors; existing analyzer/obsolete API warnings only).
- Final backend suite: 315 passed, 0 failed, 0 skipped.
- Focused C8 suite: 36 passed, 0 failed, 0 skipped.
- Explicit migration qualification: 3 passed, 0 failed, 0 skipped.
- Frontend: 31 tests across 3 files passed; clean install, lint, TypeScript and production build passed.
- Pre-C8 baseline: 279 backend tests and 24 frontend tests passed.
- Canonical lifecycle: Normal → ActiveUnack; independent acknowledgement and process return; ClearedAck rearms a new stable occurrence identity.
- Migration: empty and representative dual-domain C7 databases upgrade additively and idempotently; acknowledgement and unrelated Asset/Tag data remain preserved.
- Operator convergence: `/api/alarms`, SCADA widgets, Faceplate context, alarm console, Asset/reporting consumers and SignalR deltas use canonical occurrences.
- Authorization: Viewer reads, Operator acknowledges/shelves, Supervisor engineers definitions and suppression; authenticated actor metadata is persisted.
- External gates awaiting PR: GitHub Actions backend/frontend plus industrial protocol integration and industrial recovery/failure smoke.
- Non-mandatory debt: compatibility CLR/table names remain until a separately versioned wire-contract retirement; browser E2E remains outside the current Vitest harness; physical industrial qualification remains in required PR CI.
**IN PROGRESS — NOT LOCAL COMPLETE**

The current C8 change establishes `alarm_rules` / `alarm_events` and `AlarmEvaluatorService` as the only registered runtime alarm truth, adds the canonical `/api/alarms` family, removes the legacy evaluator/escalation worker from composition, redirects the duplicate executive alarm workflow, and additively imports `AlarmRule` / `AlarmInstance` records with deterministic provenance. The pre-C8 baseline was 279 backend and 24 frontend tests; the current branch qualifies at 281 backend tests and 24 frontend tests, including two focused convergence/migration tests.

C8 is not marked local complete because the full requested qualification matrix (including comprehensive evaluator transition, API/RBAC, live reconciliation, snapshot-field population, semantic binding, archive/delete, and scale tests) is not yet represented by focused automated coverage. C0–C7 remain COMPLETE. No C9 work has started.
