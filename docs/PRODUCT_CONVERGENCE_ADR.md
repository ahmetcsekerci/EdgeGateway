# Product Convergence Architecture Decisions

## ADR-C6 — Published configuration is an immutable pointer (Accepted)

SCADA runtime reads only a screen's Published revision. Draft and Validated revisions are engineering data and cannot be requested through the runtime route. Publish atomically advances a pointer after authoritative validation; rollback creates a new publication from an old payload. Published screens pin Symbol/Faceplate revisions. Asset-bound instances retain `AssetId + SemanticRole`, resolving the current canonical Tag instead of persisting protocol addresses. The visualization Module owns this surface and control commands remain in the existing Tag write/SBO boundary.

Status: **Accepted for convergence** (2026-08-12)

## ADR-1 — Canonical industrial asset model

Introduce persistent `Site`, flexible hierarchical `IndustrialAsset`, `Device`, and existing `TagDefinition` relationships. Hierarchy levels are typed but optional; deployments are not forced to instantiate Enterprise/Area/Line/Cell. `AssetId` becomes the joining key for SCADA, alarms, incidents, work orders, OEE, energy, diagnostics, reporting, AI and fleet inventory. Existing tags must migrate without loss. Organization-chart and adapter-instance concepts must not masquerade as industrial assets/devices.

## ADR-2 — One alarm truth

Converge both current alarm families into `AlarmDefinition` and `AlarmOccurrence`/`AlarmInstance`. Migration must retain rule configuration and event history. Until C8 completes, the capability matrix explicitly labels alarms duplicated/conflicting; neither domain may independently gain new product features.

## ADR-3 — Modular monolith

Keep one deployable runtime with module registration and endpoint mapping boundaries for identity, assets, protocols, historian, alarms, control, SCADA, maintenance, analytics, deployment, fleet and AI. Gradually extract orchestration from `Program.cs`; do not perform a risky rewrite and do not introduce microservices, MediatR, Kafka or event sourcing without measured need.

The data plane has no dependency on AI, reporting, the browser, a fleet manager or internet availability. Module dependency and endpoint-authorization architecture tests will enforce this boundary.

C3 establishes `IEdgeModule` plus `ModuleCatalog` as the single executable runtime module model. Active modules are explicitly listed rather than discovered by assembly scanning. The catalog owns validation and deterministic topological composition; modules own product DI, endpoints, and hosted-service metadata. `Program.cs` retains cross-cutting Host and startup orchestration. Foundation-only types are deliberately absent from the catalog, and module registration is technical availability rather than commercial packaging.

## ADR-4 — Local-first and offline

Acquisition, historian, alarms, authorized control, SCADA runtime, identity and recovery operate locally. Cloud AI and fleet services are optional and must fail independently. Normal runtime requires no internet. Remote management cannot bypass local authorization, HA fencing, audit or control safety.

## ADR-5 — AI is advisory only

One future Investigation workflow may read bounded evidence and return observed facts, hypotheses, missing data, evidence, confidence and human checks. AI providers and tools cannot invoke `TagWriteService`, recipes or other actuators. Provider failure cannot affect the data plane.

## ADR-6 — SQLite role and limits

SQLite remains the configuration, operational and historian store for the current single-node product. WAL, durable historian row IDs and explicit migrations are useful foundations. The repository has no trustworthy 5k–50k tag benchmark evidence, tiered historian design, or proven dual-node storage failure behavior. Do not replace SQLite by convention: C9/C19 benchmarks determine supported profiles and whether a pluggable historian backend is justified.

## ADR-7 — HA target architecture

Supported claims are staged:

- **Level 0:** standalone gateway process (current support claim).
- **Level 1 target:** single gateway, durable disk and supervised restart, after measured recovery tests.
- **Level 2 target:** two physical nodes, active/passive, after partition/fencing/replication tests establish RPO/RTO.

Retain fencing epochs and evolve toward `ILeadershipCoordinator` and `IReplicaTransport`. Every external/destructive side effect must check leadership/fence ownership. Shared SQLite coordination is an implementation, not proof of Level 2 resilience; no zero-data-loss claim is made.

## ADR-8 — Synchronization semantics

`Sync:Enabled=false` means no synchronization worker runs and health reports `Disabled`; a no-op target is not a delivery path. `Sync:Enabled=true` requires a valid absolute HTTP(S) target at startup. The HTTP target advances the durable row cursor only when the receiver explicitly acknowledges the last row ID. Runtime health exposes configuration state, target, backlog, acknowledged row, success/error and retry state. Future C4 work adds persistent routes, quarantine and richer metrics.

## ADR-9 — Authorization source of truth

ASP.NET Core JwtBearer authentication plus authorization policies is the sole runtime authorization pipeline. `JwtAuthMiddleware` remains test/compatibility code only; `UseJwtAuth()` is a no-op and is not called by runtime composition. Misleading endpoint comments must refer to policies, not the compatibility middleware.

## ADR-10 — Connectivity direction is explicit

Southbound Connections acquire and normalize industrial telemetry; Northbound Data Routes export explicitly selected local Tags. `AdapterInstance` remains the compatible Connection persistence identity, while persistent `DataRoute` is the only outbound route model. Routes consume the durable local historian, are bounded and independently supervised, and cannot invoke the control path. HTTP retains explicit ACK/cursor semantics; MQTT and Sparkplug publish real protocol payloads without turning broker availability into a data-plane dependency.

## ADR-11 — One reviewed Tag engineering mutation pipeline

`TagDefinition` remains canonical. C5 derives mutable engineering paths while retaining stable identity, extends C2 Asset Templates, and references C4 Connections. Manual, bulk, CSV, XLSX, and template changes share centralized validation and a fingerprinted plan. Apply is explicit, transactional, revision-audited, and dependency-protected. Scan Classes represent polling and event-driven acquisition honestly; Historian Policies are engineering hooks, not storage redesign.
