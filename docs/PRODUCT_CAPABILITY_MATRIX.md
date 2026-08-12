# Product Capability Matrix

## C7 addition — Operator SCADA Runtime

| Capability | Status | Evidence |
|---|---|---|
| Published-only screen runtime and revision metadata | LOCAL COMPLETE — PR CI PENDING | Viewer-authorized immutable runtime endpoints and C7 lifecycle tests |
| Batched initial snapshot and semantic rebinding | LOCAL COMPLETE — PR CI PENDING | Runtime resolver, canonical Tag quality/stale metadata, direct and Asset/SemanticRole tests |
| Race-safe live/reconnect and scoped dispatch | LOCAL COMPLETE — PR CI PENDING | Authenticated SignalR bridge, timestamp-monotonic store, 100/500 subscription cleanup tests |
| Workstation fit/fullscreen and operator isolation | LOCAL COMPLETE — PR CI PENDING | Uniform fit/letterbox utility and runtime-only canvas without engineering grid/handles |
| Safe controls, alarm/trend and Faceplate context | COMPLETE (preserved) | Existing SBO/write, Alarm, Historian, pinned template and widget error-boundary paths |

## C6 addition — SCADA Engineering Studio 2.0

| Capability | Status | Evidence |
|---|---|---|
| Draft/Validated/Published screens, immutable revisions, atomic publish and rollback | COMPLETE (local; PR CI pending) | C6 screen/revision persistence, runtime-only Published API and lifecycle tests |
| Multi-select, align/distribute, group, lock/hide, Layers, z-order, grid, zoom/pan, copy and bounded undo | COMPLETE (local; PR CI pending) | Studio toolbar/canvas/Layers and deterministic Vitest suite |
| Symbol/Faceplate Templates and pinned versions | COMPLETE (local; PR CI pending) | Template/revision persistence and version-isolation tests |
| Asset + SemanticRole and direct Tag binding | COMPLETE (local; PR CI pending) | Canonical Tags lookup and concrete Tag rebind regression |
| Validation and versioned import/export | COMPLETE (local; PR CI pending) | Authoritative validator and compatibility/dry-run tests |

**Audit baseline:** `149d322` (current master-equivalent merge), inspected 2026-08-12.

**Rule:** a user-facing capability is `COMPLETE` only when domain, persistence, application workflow, authorized API, UI, observability, and automated tests are connected. Tests alone do not prove runtime integration.

| Capability | Actual state | Runtime evidence / gap | Convergence direction |
|---|---|---|---|
| Asset model | COMPLETE | Persistent Site/Asset hierarchy, templates, authorized API, engineering workflow, safe hierarchy/deletion and real telemetry/alarm/historian/maintenance/diagnostic aggregation are connected and explicitly owned by the active `assets` module. | C2 complete; C3 composition ownership |
| Device model | COMPLETE | IndustrialDevice is distinct from AdapterInstance and joins optional Adapter, Asset and Tags; module ownership is explicit while connection redesign remains deferred. | C2 complete; C3 composition ownership; C4 connectivity depth |
| Tags / Tag Engineering 2.0 | LOCAL COMPLETE — PR CI PENDING | Canonical `TagDefinition` now adds derived paths, reusable Scan/Historian policy, C2 template instantiation, centralized protocol validation, shared CSV/XLSX dry-run/diff, atomic bulk apply, immutable revisions, dependency protection, paged APIs, and reviewed UI. | C5 local qualification |
| OPC UA client | PARTIALLY INTEGRATED | Southbound adapter, subscriptions and smoke coverage exist; trust workflow and professional browsing/diagnostics are incomplete. | C4 |
| Modbus TCP | PARTIALLY INTEGRATED | Southbound adapter and smoke coverage exist; grouped scheduling and connection engineering remain incomplete. | C4 |
| Modbus RTU | PARTIALLY INTEGRATED | Adapter foundation exists; field-grade bus scheduling and integration evidence are incomplete. | C4 |
| MQTT | PARTIALLY INTEGRATED | Southbound adapter exists; TLS/QoS/topic engineering is not a complete workflow. | C4 |
| Sparkplug B | PARTIALLY INTEGRATED | Adapter and conformance helpers/tests exist; full lifecycle and safe command integration remain incomplete. | C4 |
| northbound MQTT | COMPLETE | Persistent explicit-selection DataRoute, real MQTT publisher, bounded historian-backed delivery, health/counters, API and engineering UI. | C4 |
| northbound HTTP | COMPLETE | Canonical DataRoute reuses ACK-validated durable-row delivery; matching ACK is mandatory before persistent cursor advancement, with health and engineering workflow. | C0/C4 |
| northbound Sparkplug B | COMPLETE | Canonical DataRoute publishes real Tahu-wire scalar NDATA protobuf with explicit selection/mapping and honest bounded at-least-once semantics. | C4 |
| OPC UA Server | NOT IMPLEMENTED | No northbound normalized namespace server. | C4 design and evidence-gated delivery |
| store-and-forward | PARTIALLY INTEGRATED | Durable row-ID cursor, retrying HTTP target and credential-redacted health API exist; ACK, last error and retry state survive restart. Routing, quarantine and long-outage operational UX remain. | C0/C4 |
| historian | PARTIALLY INTEGRATED | SQLite samples preserve row ID, quality and timestamps; tiered retention/aggregates and measured limits are absent. | C9/C19 |
| trends | PARTIALLY INTEGRATED | History queries and basic charts exist; multi-pen investigation and quality-gap workflow are incomplete. | C9 |
| alarms | DUPLICATED / CONFLICTING | `AlarmRule`/`AlarmInstance` and `ScadaAlarmRule`/`ScadaAlarmEvent` both exist. | C8 preserve history and converge |
| alarm management | PARTIALLY INTEGRATED | Ack/shelving/escalation UI exists in one alarm path; rationalization, suppression governance and KPIs are incomplete. | C8 |
| incidents | FOUNDATION ONLY | Domain lifecycle and unit tests only; no repository, authorized API, frontend or operational workflow. | C11 after C2/C8 |
| work orders | PARTIALLY INTEGRATED | Persistence, service, API and UI exist; no canonical Asset/Incident relationship. | C11 |
| OEE | PARTIALLY INTEGRATED | Engine/API/UI and coverage logic exist; configuration relies on tag IDs rather than production assets/runs. | C12 |
| energy | PARTIALLY INTEGRATED | Engine and dashboard data exist; canonical meter/asset aggregation workflow is absent. | C12 |
| reports | PARTIALLY INTEGRATED | Scheduled/report generation infrastructure exists; asset context and complete lifecycle remain incomplete. | C12/C18 |
| SCADA designer | PARTIALLY INTEGRATED | Widget canvas and layout persistence exist; production revision lifecycle and reusable engineering are incomplete. | C6 |
| SCADA runtime | PARTIALLY INTEGRATED | Kiosk/runtime and live bindings exist; operator navigation and degraded-quality workflows are incomplete. | C7 |
| faceplates | FOUNDATION ONLY | Widget/model concepts do not form reusable asset-semantic faceplates. | C6 |
| templates | FOUNDATION ONLY | Layout/widget reuse is not a canonical Asset/Symbol/Faceplate template workflow. | C2/C6 |
| recipes | NOT IMPLEMENTED | No approved, audited recipe revision/application workflow. | C10 |
| control | PARTIALLY INTEGRATED | Server-side SBO, RBAC, HA fence and audit exist; canonical asset permissions, limits and interlocks remain. | C10 |
| audit | PARTIALLY INTEGRATED | Several workflows write audit/history records; there is no single comprehensive audit trail/export. | C3/C13 |
| users/RBAC | PARTIALLY INTEGRATED | Native ASP.NET Core JwtBearer/authorization is runtime truth with user persistence/admin APIs. Resource scopes and safer browser sessions remain. | C13 |
| certificates | FOUNDATION ONLY | OPC UA file/trust primitives exist; no complete inventory/trust UI and audit workflow. | C13 |
| secrets | FOUNDATION ONLY | providers/redaction primitives and tests exist but credentials do not consistently resolve through `ISecretProvider`. | C13 |
| backup | PARTIALLY INTEGRATED | Backup endpoints exist and separate validation primitives are tested; contents/manifest and operational validation are not converged. | C16 |
| restore | NOT IMPLEMENTED | No staged, validated, rollback-capable runtime workflow. | C16 |
| upgrade | FOUNDATION ONLY | compatibility/signed-package policies exist; no staged upgrade activation workflow. | C16 |
| HA | PARTIALLY INTEGRATED | Shared-SQLite lease/fencing/replication exists. Field failure evidence and Level 2 claims are not established. | Supported today: Level 0; C14 validates higher levels |
| fleet management | FOUNDATION ONLY | Identity/heartbeat/config fingerprint contracts and tests exist; no runtime fleet endpoint/UI or manager. | C17 |
| commissioning | PARTIALLY INTEGRATED | discovery and assessment foundations/API pieces exist; no end-to-end evidence/report wizard. | C15 |
| diagnostics | PARTIALLY INTEGRATED | diagnostics API/UI and metrics exist; consistent subsystem health and trace workflow remain incomplete. | C18 |
| AI | PARTIALLY INTEGRATED | Layout/analysis services are wired; Operations Advisor is foundation-only. Architectures overlap and lack one evidence-linked investigation flow. No actuator access is intended. | C20 |
| support bundle | FOUNDATION ONLY | redacting generator and unit test exist; no authorized runtime workflow/doctor operation. | C18 |
| offline deployment | PARTIALLY INTEGRATED | Runtime is local and does not require cloud; build/install/upgrade artifacts and documented disconnected validation are incomplete. | C22 |
| product information architecture | COMPLETE | Job-oriented, role-aware grouped navigation, operational workspace summaries, canonical routes, breadcrumbs/page context, and legacy redirects are connected in the frontend. Backend policies remain authoritative. | C1 baseline; future Playwright E2E |

## P16–P24 audit

| Prior phase | Classification | Missing integration links |
|---|---|---|
| P16 Incident lifecycle | FOUNDATION ONLY | persistence, service, API, authorization, UI, asset/alarm/work-order workflow |
| P18 OT security | FOUNDATION ONLY | provider consumption, certificate inventory persistence/API/UI, operational audit |
| P19 backup validation | FOUNDATION ONLY | convergence with backup endpoints, immediate validation, restore activation/drill |
| P20 fleet heartbeat | FOUNDATION ONLY | runtime endpoint, real subsystem inputs, authorization, local Fleet UI |
| P21 signed configuration package | FOUNDATION ONLY | receive/stage/approve/apply/rollback persistence and runtime workflow |
| P22 reliability analytics | FOUNDATION ONLY | application service/API/UI and canonical asset/incident inputs |
| P23 Operations Advisor | FOUNDATION ONLY | provider/application/API/UI, bounded real context and deep links |
| P24 support bundle | FOUNDATION ONLY | authorized API/CLI, bounded log collection and operator workflow |

## Intentional boundaries

Safety PLC/SIS behavior, deterministic control, autonomous AI writes, DCS replacement, and mandatory-cloud operation are **INTENTIONALLY OUT OF SCOPE**. Direct PLC/device writes remain human-authorized, server-validated and fail-closed.

## C8 canonical alarm convergence

| Capability | Integration depth | C8 evidence |
|---|---|---|
| Canonical alarm definitions and occurrences | Runtime | `alarm_rules` / `alarm_events` are the only evaluator truth; legacy tables are idempotent import sources. |
| Lifecycle and chatter control | Runtime | Active/Cleared × Ack/Unack state machine, deadband, debounce, on/off delay, quality gating and restart recovery. |
| Operator actions | Runtime | Authorized, audited acknowledgement, bounded shelving/expiry/unshelve, and distinct definition suppression. |
| SCADA/Asset/reporting convergence | Runtime | Operations console, widgets, Asset detail, OEE and reporting consume canonical `alarm_events`. |
| Legacy migration | Qualified | Both AlarmRule/AlarmInstance and ScadaAlarmRule/ScadaAlarmEvent data are preserved with deterministic provenance. |
