# EdgeGateway Module Architecture

Status: C3 local implementation (2026-08-12)

## Runtime model

EdgeGateway remains one ASP.NET Core process and one persistence topology. `IEdgeModule` is the only runtime module contract. Each module declares a stable ID, a human-readable owned capability, architectural plane, dependencies, source-path ownership, owned hosted-service types, service registration, and endpoint mapping. Lifecycle members are not imposed when a module has no lifecycle work.

`ModuleCatalog` rejects blank identity/ownership, duplicate IDs, duplicate or missing dependencies, self-dependencies, data-plane dependencies on presentation/intelligence, and cycles. It uses an ordinally sorted Kahn topological sort, so startup and endpoint mapping are deterministic even if catalog insertion order changes. Errors identify the affected modules.

```mermaid
graph TD
  platform --> identity
  platform --> assets
  platform --> ha[high-availability]
  platform --> connectivity
  ha --> connectivity
  platform --> tags
  connectivity --> tags
  ha --> tags
  tags --> historian
  historian --> alarms
  historian --> visualization
  alarms --> visualization
  tags --> visualization
  assets --> maintenance
  alarms --> maintenance
  historian --> analytics
  alarms --> analytics
  analytics --> ai[ai-advisory]
  alarms --> ai
  platform --> system
  ha --> system
```

## Active ownership

| Module | Capability and owned composition | Hosted/background ownership |
|---|---|---|
| `platform` | SQLite platform, migrations, retention primitives | purge/retention |
| `identity` | users and native ASP.NET Core RBAC endpoints | none |
| `assets` | C2 Site/Asset/Device/Template repository and API | none |
| `high-availability` | leadership, replication barrier, write fencing status | leadership service |
| `connectivity` | adapter repository/factory/lifecycle, discovery and adapter API | adapter lifecycle |
| `tags` | tag repository, acquisition, calculated tags, supervisory writes and primary API | ingestion and calculated tags |
| `historian` | history query and explicitly configured store-and-forward | sync worker only when `Sync:Enabled=true` |
| `alarms` | both existing alarm stores/evaluation and notifications (without C8 domain redesign) | evaluation and escalation |
| `visualization` | SCADA layouts, live telemetry, SCADA API and `/hubs/edge` | telemetry broadcaster |
| `maintenance` | work-order persistence/service/API | none |
| `analytics` | OEE, energy and reports | report scheduler |
| `ai-advisory` | existing configured advisory/layout/anomaly services and API | anomaly bootstrap |
| `system` | health, diagnostics, backup and metrics surfaces | none |

The catalog expresses technical runtime availability: registered, dependency-valid modules are active. It is not a licensing/package model.

## Composition sequence

`Program.cs` owns process paths/logging, configuration overlays, JWT/Data Protection, CORS, JSON/AOT and SignalR infrastructure, forwarded headers, middleware order, SPA fallback, migration/seed orchestration, and process start/stop. It calls `AddEdgeGatewayModules`, builds the host, then calls `ModuleCatalog.MapEndpoints`. Product repositories, services, workers, and route families are no longer enumerated there.

All module service registrations execute in dependency order before `builder.Build()`. Endpoint mapping uses the same order. Database schema migration still occurs once before runtime workers start; the shared SQLite database and C2 additive migrations are unchanged. Report table initialization and the initial administrator seed remain explicit startup work because they cross module/process bootstrap concerns.

Authorization remains the native JwtBearer/fallback-policy pipeline. Modules map the existing endpoint extension methods without route changes. The SignalR module preserves `/hubs/edge` and its viewer policy. Source-generated `EdgeJsonContext` remains cross-cutting Host infrastructure.

## Foundation-only policy

The catalog is explicit rather than assembly-scanned. Fleet foundations, Operations Advisor, incidents, `BackupValidator`, support-bundle foundations, configuration packages, and other type-only foundations are not catalog modules and are not activated by C3. Optional store-and-forward starts only under its existing validated configuration. This policy prevents a type's existence from becoming a product availability claim.

## Adding a module

1. Implement `IEdgeModule` (normally via the small `EdgeModuleBase`) with a stable ID, meaningful capability, plane, dependencies, and owned paths.
2. Put product DI and endpoint mapping in that module; keep cross-cutting transport/security configuration in the Host only when central ownership is clearer.
3. Declare every hosted service in `HostedServices` as well as registering it.
4. Add the module explicitly to `EdgeGatewayModules.CreateCatalog`; do not use assembly scanning.
5. Add graph, composition, route, authorization, and foundation-activation tests as applicable.
6. Run the complete backend and frontend qualification. A cycle, missing dependency, duplicate ID, or invalid direction must be fixed rather than bypassed.
