# EdgeGateway — Enterprise SCADA Gap Analysis & Phased Roadmap

## Benchmark: Inductive Automation Ignition · PTC Kepware · AVEVA System Platform · Siemens WinCC / Industrial Edge

---

## 📊 1. Executive Gap Analysis Table

| Category                               | Feature / Functionality                 | Current State in EdgeGateway Code                                                                                                                                                                                                                                                                                | Industry Standard Gap                                                                                                                                                                                                                | Criticality |
| -------------------------------------- | --------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------- |
| **Data Persistence & Historian**       | Store-and-Forward (SaF)                 | `ISyncTarget` interface defined; only `NoOpSyncTarget` wired in DI (Program.cs:353). `DataSyncWorker` polls watermark-based ACK table but pushes to a no-op. No buffered offline queue with replay.                                                                                                              | Ignition provides SaF via gateway network with automatic reconnect/backfill. Kepware has offline caching with automatic forward on reconnect.                                                                                        | **High**    |
| **Data Persistence & Historian**       | Automated DB partition/purging          | `PurgeBackgroundService` (Retention infra) purges `SensorData` only by max age. `tag_write_logs` and `alarm_events` tables have no retention policy — grow unbounded. WAL-mode SQLite is present with graceful fallback.                                                                                         | Ignition/Aspentech use TSDB with automated partition roll-off and backup-before-purge.                                                                                                                                               | **High**    |
| **Data Persistence & Historian**       | WAL-mode SQLite / TSDB optimizations    | `SqliteConnectionFactory` negotiates WAL → TRUNCATE → DELETE, sets `busy_timeout=10s`, creates DB directory. Single SQLite file — no TSDB.                                                                                                                                                                       | Enterprise SCADA requires time-series optimized storage (TimescaleDB, InfluxDB, or dedicated historian engine).                                                                                                                      | **Med**     |
| **Security, Compliance & Audit**       | 21 CFR Part 11 / GAMP 5 Audit Trail     | `SboAuditLog` model and `TagWriteService` exist with SBO lifecycle (Select→Confirm→Execute→Complete/Fail). Stored in append-only `SbO_AuditLog` table. BUT: tag write endpoint `/api/tags/{id}/write` is **not in JWT protected paths** (existing doc confirms this). `userId` taken from request body, not JWT. | Full 21 CFR Part 11 requires: immutable hashed audit chain, electronic signature on all GxP operations, tamper-evident log export, and non-repudiation. Current SBO model is correctly designed but auth gap invalidates compliance. | **High**    |
| **Security, Compliance & Audit**       | Tag-level Write ACLs                    | `RbacAuthorization` uses role-level policies (viewer/operator/supervisor/admin). No per-tag or per-area ACL mapping. All operators can write to all writable tags.                                                                                                                                               | Ignition/Aveva support tag-level security with area-based or asset-based scoping.                                                                                                                                                    | **High**    |
| **Security, Compliance & Audit**       | mTLS / Certificate management           | OPC UA `AcceptUntrustedCertificates` flag with production warnings. No mTLS between gateway components. No LDAPS/AD integration for operator auth.                                                                                                                                                               | Siemens Industrial Edge enforces mTLS for all inter-component communication. Kepware supports certificate-based auth.                                                                                                                | **Med**     |
| **Advanced Alarm & Event (ISA-18.2)**  | Alarm Shelving (time-bound suppression) | `AlarmEngine` supports evaluate/ACK lifecycle. `AlarmEscalationService` exists as hosted service (Program.cs:287). No shelving — operator cannot temporarily suppress an alarm with auto-unshelve timer.                                                                                                         | ISA-18.2 §10 defines shelving with one-shot, timed, and continuous modes. Ignition has full shelving UI.                                                                                                                             | **High**    |
| **Advanced Alarm & Event (ISA-18.2)**  | Alarm Flood Suppression                 | Not implemented. No flood detection (alarms/minute threshold) or dynamic suppression.                                                                                                                                                                                                                            | ISA-18.2 §11 requires flood detection with automatic suppression and summary notification. AVEVA has flood filtering.                                                                                                                | **High**    |
| **Advanced Alarm & Event (ISA-18.2)**  | Dynamic Alarm Thresholds                | Alarm rules have static thresholds in `AlarmRule` model. No concept of plant operating state (startup/shutdown/steady) with dynamic threshold sets.                                                                                                                                                              | Ignition supports state-based alarm thresholds via gateway tag-driven state machine.                                                                                                                                                 | **Med**     |
| **Edge Protocol & Gateway Resilience** | Sparkplug B full payload compliance     | `SparkplugBAdapter` and `SparkplugBEncoder` implement NBIRTH/NDEATH/DBIRTH/DDEATH/NDATA/DDATA/NCMD/DCMD with JSON-based encoding. Has will message, sequence numbering, metric aliasing. Good state but uses JSON instead of Protobuf binary (per spec).                                                         | Eclipse Tahu spec requires Google Protobuf binary encoding for production compliance. JSON is acceptable for prototyping.                                                                                                            | **Med**     |
| **Edge Protocol & Gateway Resilience** | Gateway Failover / HA (Active-Passive)  | No HA. Single-node SQLite is SPOF. No leader election, no WAL shipping, no virtual IP failover.                                                                                                                                                                                                                  | Kepware Redundancy provides active-passive with auto-failover. Ignition Gateway Network has redundancy built-in.                                                                                                                     | **High**    |
| **Edge Protocol & Gateway Resilience** | Modbus RTU (Serial RS-485)              | `ModbusRtuAdapter` fully implemented with `System.IO.Ports` — parity, baud rate, stop bits, endianness all configurable. Also has `ModbusTcpAdapter` and `MqttTestAdapter`.                                                                                                                                      | ✓ Feature complete.                                                                                                                                                                                                                  | **Low**     |
| **SCADA Graphics / HMI**               | Dynamic SVG symbol library              | Frontend has `ProcessWidgets.tsx` (Tank, Pump, Valve, Gauge, Indicator, Toggle, MultiState, ValueLabel) — all with SVG animations and live binding via `useTagValue`.                                                                                                                                            | Ignition Perspective has extensive symbol library with property binding. EdgeGateway's widget set covers core P&ID symbols but lacks pipe, motor, conveyor, heat exchanger.                                                          | **Med**     |
| **SCADA Graphics / HMI**               | Zoom/pan canvas                         | Not implemented. Designer `Canvas.tsx` exists but no zoom/pan gesture support visible in attached code.                                                                                                                                                                                                          | All enterprise HMI runtimes (Ignition Vision, WinCC, Citect) support zoom/pan.                                                                                                                                                       | **Med**     |
| **Reporting, OEE & Analytics**         | Scheduled PDF/Excel report generator    | `ExcelService` and `CsvService` exist for import/export. No scheduled report generator, no PDF engine (QuestPDF not referenced), no email distribution of reports.                                                                                                                                               | AVEVA/Aspentech have built-in report schedulers with PDF crystal reports. Ignition has reporting module.                                                                                                                             | **High**    |
| **Reporting, OEE & Analytics**         | OEE calculations                        | `OeeEngine` (KPI/OeeEngine.cs) computes Availability × Performance × Quality with downtime breakdown. `IOeeEngine` interface is well-defined.                                                                                                                                                                    | Functional but unverified against production OEE standards (ISO 22400).                                                                                                                                                              | **Med**     |
| **System Health & Diagnostics**        | Resource exhaustion guards              | `IDiskMonitor` checks disk usage percentage. `RetentionEngine` purges based on disk pressure. No memory/cpu throttle, no buffer queue depth monitoring for Channel<T>.                                                                                                                                           | Kepware has built-in diagnostics with SNMP traps. Ignition gateway has performance metrics dashboard.                                                                                                                                | **Med**     |
| **System Health & Diagnostics**        | Protocol adapter auto-recovery          | `AdapterManager.StartWithRetryAsync` implements exponential backoff (2s–60s). `ReconnectAsync` on adapters. Health status `Healthy/Degraded/Faulted` tracked.                                                                                                                                                    | ✓ Good recovery pattern. Could add dead-adapter restart watchdog.                                                                                                                                                                    | **Low**     |
| **Security**                           | Tag write endpoint authentication       | `POST /api/tags/{id}/write` is NOT in `JwtAuthMiddleware._protectedPaths`. Confirmed: anonymous writes reach `TagWriteService`. `userId` comes from request body.                                                                                                                                                | Critical vulnerability — arbitrary tag writes possible without authentication.                                                                                                                                                       | **High**    |
| **Security**                           | Security headers                        | `SecurityHeadersMiddleware` applied (HSTS, CSP, XFO, XCTO).                                                                                                                                                                                                                                                      | ✓ Present.                                                                                                                                                                                                                           | **Low**     |
| **Security**                           | Rate limiting                           | `RateLimitingMiddleware` applied — IP-based rate limiting with 429 response.                                                                                                                                                                                                                                     | ✓ Present.                                                                                                                                                                                                                           | **Low**     |
| **Testing**                            | Automated test coverage                 | 6 test files in `tests/EdgeGateway.Core.Tests/`: DeadbandFilter, IngestionWorker, PasswordHasher, PurgeEngine, RbacAuthorization, ExpressionEvaluator. ~5% coverage. No integration tests.                                                                                                                       | Enterprise platforms require 80%+ unit coverage + integration tests for all protocol adapters.                                                                                                                                       | **High**    |

---

## 🗺️ 2. Phased Development Roadmap

### 🔴 Phase 1: Hardening & Operational Compliance (Immediate Production Essentials)

_Target: Achieve audit-trustworthy, resilient edge operations ready for production plant deployment._

| #       | Feature                                                                                                                                                                                                                                                                  | Effort | Dependencies | Success Criteria                                                                                     |
| ------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------ | ------------ | ---------------------------------------------------------------------------------------------------- |
| **1.1** | **Secure tag write endpoint** — Move `POST /api/tags/*/write` behind JWT auth, extract `userId` from JWT `sub` claim (not request body), require Operator+ role for writes, require Admin/Supervisor for SBO confirmation.                                               | 3h     | —            | Anonymous writes return 401; audit trail records correct operator identity.                          |
| **1.2** | **21 CFR Part 11 Audit Trail hardening** — Add tamper-evident hash chain to `SbO_AuditLog` (SHA-256 chain linking rows), add immutable export endpoint (signed JSON/PDF), add retention policy for audit log (configurable `AuditMaxAgeDays` already in `PurgeOptions`). | 5h     | 1.1          | Each audit entry links to previous via hash; export produces verifiable chain.                       |
| **1.3** | **Store-and-Forward (SaF) implementation** — Replace `NoOpSyncTarget` with a real implementation: buffer data in SQLite `offline_queue` table during disconnect, forward to cloud/MQTT on reconnect with backfill, track watermark per table.                            | 8h     | —            | Network disconnect → data buffered locally → auto-forwarded on reconnect; no data loss.              |
| **1.4** | **Alarm Shelving (ISA-18.2 §10)** — Add `shelved_until` and `shelved_by` fields to `AlarmInstance`. One-shot shelving with configurable timeout. Shelved alarms excluded from active alarm count but visible in shelved-alarms view. Auto-unshelve on timeout expiry.    | 6h     | —            | Operator shelves alarm → alarm suppressed for T minutes → auto-reactivates; shelving events audited. |
| **1.5** | **Audit & alarm event retention** — Extend `PurgeBackgroundService` to purge `tag_write_logs` and `alarm_events` with same `AuditMaxAgeDays` policy. Add export-before-purge hook.                                                                                       | 3h     | —            | Audit and alarm tables don't grow unbounded; export file created before purge.                       |
| **1.6** | **Tag-level Write ACLs** — Extend `TagDefinition` with optional `WriteRoles` field (comma-separated roles or area ID). `TagWriteService` checks role-level AND tag-level ACL before allowing write. Admin UI for assigning ACLs to tags.                                 | 6h     | 1.1          | Operator-A can write to Pump-1 tags but not Pump-2 tags per ACL config.                              |
| **1.7** | **Integration test harness** — Add xUnit integration tests using TestContainers to spin up simulator stack (OPC UA + Modbus + MQTT) and verify discovery + import + live streaming end-to-end per protocol.                                                              | 6h     | —            | CI gate passes full cross-protocol integration test suite.                                           |

**Phase 1 Total: ~37h**

---

### 🟡 Phase 2: Advanced Edge Protocols & HMI Graphics

_Target: Feature parity with Tier-2 SCADA platforms in protocol support and operator HMI._

| #       | Feature                                                                                                                                                                                                                                                   | Effort | Dependencies | Success Criteria                                                                                           |
| ------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------ | ------------ | ---------------------------------------------------------------------------------------------------------- |
| **2.1** | **Sparkplug B Protobuf compliance** — Replace JSON encoding in `SparkplugBEncoder` with Google Protobuf binary (Eclipse Tahu `.proto` schema). MQTT payloads use compact binary format.                                                                   | 6h     | —            | Sparkplug B messages validate against Eclipse Tahu conformance test suite.                                 |
| **2.2** | **OPC UA Alarms & Conditions (A&C)** — Extend `OpcUaAdapter` to subscribe to A&C events from OPC UA servers. Map `AlarmConditionType` to internal `AlarmInstance` model. Bidirectional ACK sync.                                                          | 8h     | —            | OPC UA server alarm events appear in EdgeGateway alarm console; ACK from EdgeGateway propagates to server. |
| **2.3** | **Dynamic SVG symbol library expansion** — Add Pipe, Motor, Conveyor, HeatExchanger, Sensor widgets to `ProcessWidgets.tsx`. Each with SVG rendering, animation, live binding, and color state mapping.                                                   | 10h    | —            | P&ID screen can represent a complete process line with all equipment types.                                |
| **2.4** | **Canvas zoom/pan** — Add zoom (scroll wheel) and pan (middle-mouse drag or touch) to SCADA Designer `Canvas.tsx`. Zoom range 25%–400%. Coordinate system remapping for widgets.                                                                          | 6h     | —            | Designer canvas supports pinch-zoom on tablet, scroll-zoom on desktop, and drag-to-pan.                    |
| **2.5** | **Alarm Flood Suppression (ISA-18.2 §11)** — Add flood detection (configurable threshold: N alarms/minute). When triggered, suppress non-critical alarms and issue single "Alarm Flood Active" summary alarm. Auto-clear when rate drops below threshold. | 5h     | 1.4          | Alarm flood of 50+ alarms/min → only critical alarms visible, flood summary alarm generated.               |
| **2.6** | **Dynamic Alarm Thresholds** — Add `AlarmRule` support for state-based threshold sets. Plant operating state tag (e.g., "Plant.State") mapped to threshold profiles (Startup/Normal/Shutdown). Alarm engine evaluates against current state's thresholds. | 6h     | —            | Same tag can have different alarm limits during startup vs normal operation.                               |

**Phase 2 Total: ~41h**

---

### 🟠 Phase 3: High Availability, OEE & Enterprise Reports

_Target: Carrier-grade reliability, automated reporting, and KPI compliance._

| #       | Feature                                                                                                                                                                                                                                                           | Effort | Dependencies | Success Criteria                                                                                                 |
| ------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------ | ------------ | ---------------------------------------------------------------------------------------------------------------- |
| **3.1** | **Active-Passive HA Failover** — Implement leader election (Raft or etcd lease). Active node runs alarm engine + SMTP. Passive node synchronizes SQLite WAL (streaming replication). Virtual IP or DNS failover. Configuration auto-sync between nodes.           | 16h    | —            | Kill active node → passive takes over within 15s; no duplicate alarm notifications; data consistency maintained. |
| **3.2** | **Scheduled PDF/Excel Report Engine** — Integrate QuestPDF for PDF generation and ClosedXML for Excel. Define report templates (Daily Production Summary, Shift Report, OEE Report). Scheduler with cron expressions. Email distribution via SMTP.                | 12h    | —            | Daily shift report automatically generated as PDF at 06:00, emailed to configured recipients.                    |
| **3.3** | **OEE Engine verification & dashboard** — Validate `OeeEngine` calculations against ISO 22400. Add dedicated OEE dashboard page with Availability/Performance/Quality gauges, downtime pareto chart, and shift comparison.                                        | 8h     | 3.2          | OEE dashboard shows real-time OEE with drill-down to downtime reasons.                                           |
| **3.4** | **Comprehensive test suite** — Unit tests for alarm engine state machine, expression evaluator edge cases, OEE calculation verification. Integration tests for all 4 protocol adapters. E2E Playwright tests for critical UI paths (login, tag write, alarm ACK). | 16h    | —            | 80%+ line coverage on Core; CI gate runs integration + E2E tests.                                                |
| **3.5** | **Observability stack** — OpenTelemetry tracing for all API endpoints and adapter reads. Prometheus metrics export (tag count, alarm count, ingestion rate, adapter health). Serilog → Grafana Loki structured log shipping. Pre-built Grafana dashboards.        | 10h    | —            | Grafana dashboard shows gateway health, tag throughput, alarm rate, adapter status in real time.                 |

**Phase 3 Total: ~62h**

---

## 🚀 3. Phase 1 Deep-Dive Specification & Execution Plan

### 3.1 Secure Tag Write Endpoint (P0 — Security)

**Problem:** `POST /api/tags/{id}/write` accepts anonymous requests. Audit trail records `userId` from request body, making it spoofable.

**Technical Requirements:**

1. Add `/api/tags` to `JwtAuthMiddleware._protectedPaths` or create a new protected group for tag write routes.
2. Modify `TagWriteService.ExecuteAsync` to extract `userId` from `HttpContext.User.Identity.Name` (JWT `sub` claim) instead of request DTO.
3. Remove `UserId` field from `TagWriteRequest` DTO (or mark it obsolete and ignore server-side).
4. Require minimum `Operator` role for basic tag writes; require `Supervisor` or `Admin` for SBO confirmation.
5. Add `[RequireRole(Operator)]` attribute on the write endpoint mapping.

**Files to modify:**

- `src/EdgeGateway.Host/Api/ApiEndpoints.cs` — Add auth guard to tag write route group
- `src/EdgeGateway.Host/Scada/TagWriteService.cs` — Read identity from IHttpContextAccessor
- `src/EdgeGateway.Core/Models/SboAuditLog.cs` — Ensure `Operator` field is populated from JWT

**Database changes:** None — `SbO_AuditLog.Operator` column already exists.

**Validation:** `curl -X POST /api/tags/{id}/write` without Authorization header → 401. With valid Operator JWT → 200, audit log shows correct operator.

---

### 3.2 21 CFR Part 11 Audit Trail Hardening

**Problem:** Current SBO audit log has no tamper-evident hash chain, making it non-compliant for GxP environments.

**Technical Requirements:**

1. Add `PreviousEntryHash` column (TEXT, nullable) to `SbO_AuditLog` table.
2. On new log entry insert: compute `SHA-256(id + tagId + writtenValue + previousValue + operator + timestamp + previousEntryHash)` and store as `current_hash`.
3. Add export endpoint `GET /api/audit/export?from={ISO}&to={ISO}&format=json|csv` that produces a verifiable chain export with root hash.
4. Add verification endpoint `POST /api/audit/verify` that replays the hash chain and confirms integrity.
5. Add `PurgeOptions.AuditExportBeforePurge` flag (default: true) — when enabled, expired audit records are exported to `/data/audit_exports/` before deletion.

**Database migration (SqliteMigrator):**

```sql
ALTER TABLE SbO_AuditLog ADD COLUMN PreviousEntryHash TEXT;
ALTER TABLE SbO_AuditLog ADD COLUMN EntryHash TEXT;
-- Index for sequential chain traversal
CREATE INDEX IF NOT EXISTS idx_audit_chain ON SbO_AuditLog(Id);
```

**Files to create/modify:**

- `src/EdgeGateway.Infrastructure.Sqlite/SqliteMigrator.cs` — Add migration
- `src/EdgeGateway.Host/Api/AuditEndpoints.cs` — NEW file: export + verify endpoints
- `src/EdgeGateway.Host/Scada/TagWriteService.cs` — Compute hash chain on insert
- `src/EdgeGateway.Infrastructure.Retention/PurgeOptions.cs` — Add `AuditExportBeforePurge`
- `src/EdgeGateway.Infrastructure.Retention/PurgeBackgroundService.cs` — Export-before-purge logic

---

### 3.3 Store-and-Forward (SaF) Implementation

**Problem:** `ISyncTarget` has only `NoOpSyncTarget`. Network disconnects cause data loss.

**Technical Requirements:**

1. Create `offline_queue` table:

```sql
CREATE TABLE IF NOT EXISTS offline_queue (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    TagId TEXT NOT NULL,
    Timestamp TEXT NOT NULL,
    Value REAL NOT NULL,
    Quality INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    SyncedAt TEXT,
    RetryCount INTEGER NOT NULL DEFAULT 0,
    TargetType TEXT NOT NULL DEFAULT 'SensorData'
);
```

2. Implement `MqttSyncTarget : ISyncTarget` that pushes `SensorRecord` batches to a configurable MQTT topic (`edgegateway/{gatewayId}/data`).
3. Modify `DataSyncWorker`: on failed push → write to `offline_queue`; on successful push → drain queue (FIFO) and forward backlog.
4. Add config settings: `Sync:MqttBrokerHost`, `Sync:MqttBrokerPort`, `Sync:MqttTopicPrefix`, `Sync:MaxQueueSize`.
5. Add `GET /api/sync/status` endpoint returning queue depth, last successful sync, and oldest queued item age.

**Files to create/modify:**

- `src/EdgeGateway.Host/Workers/MqttSyncTarget.cs` — NEW file
- `src/EdgeGateway.Infrastructure.Sqlite/SqliteMigrator.cs` — Add `offline_queue` table
- `src/EdgeGateway.Host/Workers/DataSyncWorker.cs` — Queue-on-failure + drain-on-success logic
- `src/EdgeGateway.Host/Api/ApiEndpoints.cs` — Sync status endpoint
- `src/EdgeGateway.Host/Program.cs` — Replace `NoOpSyncTarget` with `MqttSyncTarget` when configured

**DI changes in Program.cs:**

```csharp
// Replace: builder.Services.AddSingleton<ISyncTarget, NoOpSyncTarget>();
var syncBroker = builder.Configuration["Sync:MqttBrokerHost"];
if (!string.IsNullOrWhiteSpace(syncBroker))
{
    builder.Services.AddSingleton<ISyncTarget, MqttSyncTarget>();
}
else
{
    builder.Services.AddSingleton<ISyncTarget, NoOpSyncTarget>();
}
```

---

### 3.4 Alarm Shelving (ISA-18.2 §10)

**Problem:** Operators cannot temporarily suppress nuisance alarms during maintenance windows.

**Technical Requirements:**

1. Add columns to `alarm_events` table:

```sql
ALTER TABLE alarm_events ADD COLUMN ShelvedAt TEXT;
ALTER TABLE alarm_events ADD COLUMN ShelvedBy TEXT;
ALTER TABLE alarm_events ADD COLUMN ShelvedUntil TEXT;
ALTER TABLE alarm_events ADD COLUMN ShelveReason TEXT;
```

2. Add to `AlarmInstance` model: `ShelvedAt`, `ShelvedBy`, `ShelvedUntil`, `ShelveReason`.
3. Extend `IAlarmEngine` with: `Task<bool> ShelveAlarmAsync(long id, string operator, TimeSpan duration, string reason, CancellationToken ct)` and `Task<bool> UnshelveAlarmAsync(long id, CancellationToken ct)`.
4. Add `AlarmShelveMonitor` background service that checks every 30s for alarms where `ShelvedUntil <= now` and auto-unshelves them.
5. Shelved alarms transition state to `"Shelved"`; excluded from `GetActiveAlarmsAsync()` but visible in `GET /api/alarms/shelved`.
6. Shelve/unshelve events written to SBO audit log.

**API Endpoints:**

- `POST /api/alarms/{id}/shelve` — Body: `{ "durationMinutes": 120, "reason": "Maintenance window" }`
- `POST /api/alarms/{id}/unshelve`
- `GET /api/alarms/shelved`

**Files to modify:**

- `src/EdgeGateway.Core/Models/AlarmInstance.cs` — Add shelving fields
- `src/EdgeGateway.Core/Abstractions/IAlarmEngine.cs` — Add shelve/unshelve methods
- `src/EdgeGateway.Host/Alarm/AlarmEngine.cs` — Implement shelving
- `src/EdgeGateway.Infrastructure.Sqlite/SqliteMigrator.cs` — Migration
- `src/EdgeGateway.Infrastructure.Sqlite/SqliteScadaAlarmRepository.cs` — Shelving queries
- `src/EdgeGateway.Host/Scada/ScadaEndpoints.cs` — Shelve endpoints
- `src/EdgeGateway.Host/Workers/AlarmShelveMonitor.cs` — NEW: auto-unshelve background service

---

### 3.5 Audit & Alarm Event Retention

**Problem:** `tag_write_logs` (`SbO_AuditLog`) and `alarm_events` grow forever.

**Technical Requirements:**

1. Extend `PurgeBackgroundService` to also purge from `SbO_AuditLog` and `alarm_events` using `AuditMaxAgeDays` (default: 365 days for audit, 90 days for alarm events).
2. Add `PurgeOptions.AlarmEventMaxAgeDays` (default: 90).
3. Before purging audit records older than threshold, export to `/data/audit_exports/audit_{yyyyMMdd}.json` if `AuditExportBeforePurge=true`.
4. Alarm events older than threshold are purged without export (recoverable from audit log if needed).

**Files to modify:**

- `src/EdgeGateway.Infrastructure.Retention/PurgeOptions.cs` — Add `AlarmEventMaxAgeDays`
- `src/EdgeGateway.Infrastructure.Retention/PurgeBackgroundService.cs` — Multi-table purge
- `src/EdgeGateway.Host/Program.cs` — Bind new PurgeOptions from config

---

### 3.6 Tag-Level Write ACLs

**Problem:** All operators can write to all writable tags.

**Technical Requirements:**

1. Add `WriteRoles` column to `Tags` table: `TEXT DEFAULT ''` (comma-separated role names or `*` for all).
2. Add `WriteRoles` to `TagDefinition` model.
3. In `TagWriteService`: after role check, verify the user's role is in the tag's `WriteRoles` list (or list is empty = any operator+ can write).
4. Add UI in `TagDetailPage.tsx` or `TagsPage.tsx` for setting per-tag write roles (multi-select from available roles).

**Database migration:**

```sql
ALTER TABLE Tags ADD COLUMN WriteRoles TEXT DEFAULT '';
```

**Files to modify:**

- `src/EdgeGateway.Core/Models/TagDefinition.cs` — Add `WriteRoles` property
- `src/EdgeGateway.Host/Scada/TagWriteService.cs` — ACL check
- `src/EdgeGateway.Infrastructure.Sqlite/SqliteMigrator.cs` — Migration
- `src/EdgeGateway.Infrastructure.Sqlite/SqliteTagRepository.cs` — Persist WriteRoles
- `frontend/src/api/types.ts` — Add `writeRoles` to TagDefinition
- `frontend/src/pages/TagsPage.tsx` or `frontend/src/pages/TagDetailPage.tsx` — ACL UI

---

### 3.7 Integration Test Harness

**Problem:** Only 6 unit test files; no cross-protocol integration tests.

**Technical Requirements:**

1. Create `tests/EdgeGateway.Integration.Tests/` project referencing `EdgeGateway.Host` and `TestContainers`.
2. Write test fixtures that spin up the simulator stack (`opc-plc`, `modbus-sim`, `mqtt-sim`) via Docker compose in TestContainers.
3. Test cases:
   - **OPC UA:** Discover tags → import → verify live telemetry via SignalR → verify data in SQLite.
   - **Modbus TCP:** Discover registers → import → verify polling → verify values match simulator.
   - **MQTT:** Discover topics → import → verify JSON payloads parsed correctly.
   - **Alarm engine:** Create rule on discovered tag → trigger alarm → verify alarm instance created → ACK → verify state transition.
   - **Tag write:** Write value → verify SBO audit log entry → verify tag value updated.
4. Add to CI pipeline: `dotnet test tests/EdgeGateway.Integration.Tests/` after build.

**Project structure:**

```
tests/
  EdgeGateway.Integration.Tests/
    EdgeGateway.Integration.Tests.csproj
    Fixtures/
      SimulatorStackFixture.cs
    OpcUaIntegrationTests.cs
    ModbusIntegrationTests.cs
    MqttIntegrationTests.cs
    AlarmIntegrationTests.cs
    TagWriteIntegrationTests.cs
```

---

## 📋 Phase 1 Execution Order & Task Breakdown

| Order | Task                               | Est. | Blocks          | Verifies                          |
| ----- | ---------------------------------- | ---- | --------------- | --------------------------------- |
| 1     | **3.1** Secure tag write endpoint  | 3h   | —               | curl 401 test                     |
| 2     | **3.6** Tag-level Write ACLs       | 6h   | After 3.1       | Role-restricted write test        |
| 3     | **3.2** Audit trail hash chain     | 5h   | After 3.1       | Hash chain verification endpoint  |
| 4     | **3.4** Alarm shelving             | 6h   | —               | Shelve/unshelve lifecycle test    |
| 5     | **3.5** Retention for audit/alarms | 3h   | —               | Purge + export verification       |
| 6     | **3.3** Store-and-Forward          | 8h   | —               | Network disconnect/reconnect test |
| 7     | **3.7** Integration test harness   | 6h   | After all above | Full CI test suite green          |

**Phase 1 Grand Total: ~37h** across 7 work packages, executable sequentially with minimal blocking dependencies.

---

## 📐 Architectural Notes for Implementation

### All Phase 1 work targets `master` branch directly.

### Database migration strategy:

- All schema changes go through `SqliteMigrator.MigrateAsync()` using `IF NOT EXISTS` / `ALTER TABLE ADD COLUMN` patterns.
- Column additions use `ALTER TABLE ... ADD COLUMN` which is idempotent in SQLite 3.25+.
- No destructive migrations — existing data preserved.

### API route grouping:

- Audit endpoints → `MapGroup("/api/audit")` with `RequireAuthorization` + `RequireRole(Supervisor)`.
- Sync status → `MapGroup("/api/sync")` with `RequireAuthorization` + `RequireRole(Supervisor)`.
- Alarm shelve → under existing `/api/alarms` route group.

### Configuration:

- New settings in `RuntimeConfig` class and persisted to `/data/config.json`.
- Environment variable overrides follow existing pattern (e.g., `Sync__MqttBrokerHost`).
- All new config keys documented in `appsettings.json`.

### Testing approach:

- Phase 1 changes are unit-testable: TagWriteService auth, audit hash chain, alarm shelve state machine, retention purge logic.
- Integration tests use Docker-hosted simulator stack from existing `docker-compose.yml`.
