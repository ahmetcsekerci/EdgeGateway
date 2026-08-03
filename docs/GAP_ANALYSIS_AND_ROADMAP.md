# EdgeGateway — Production-Ready Gap Analysis & Phased Roadmap

**Author:** Principal IIoT Systems Architect
**Date:** 2026-08-03
**Target Hardware:** Industrial CM4 / x86 IPC (Linux Debian ARM64)
**Stack:** .NET 9 Clean Architecture + React SPA (Vite + Tailwind CSS)

---

## PART I — CURRENT STATE AUDIT

### 1. Backend Core (.NET 8 C# Clean Architecture) — IMPLEMENTED ✓

| Layer                                  | Status          | Key Components                                                                                                                                                                                                                                                                           |
| -------------------------------------- | --------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `EdgeGateway.Core`                     | **Complete**    | `TagValue`, `SensorRecord`, `DataPoint`, `TagDefinition`, `TagSnapshot`, `AlarmSummary`, `SyncResult`, `Quality`, `GatewayStatus` models; `DeadbandFilter`; 11 abstractions (`IDataPipeline`, `IProtocolAdapter`, `IRetentionEngine`, `IAlarmEngine`, etc.)                              |
| `EdgeGateway.Infrastructure.Sqlite`    | **Complete**    | `SqliteBatchWriter` (WAL mode batching), `SqliteMigrator` (schema v1–v2), `SqliteMonitoringService`, `SqliteTagRepository`, `SqliteSyncStatusRepository`                                                                                                                                 |
| `EdgeGateway.Infrastructure.Retention` | **Complete**    | `DiskMonitor`, `PurgeBackgroundService` (dual-threshold: time + disk capacity emergency purge)                                                                                                                                                                                           |
| `EdgeGateway.Host`                     | **Substantial** | `IngestionWorker` (Channel<T> pipeline, 5000 capacity, batch-500), `AdapterHostedService`, `MqttTestAdapter`, `OpcUaAdapter`, `SparkplugBEncoder`, `AlarmEngine`, `ApiEndpoints`, `BackupEndpoints`, `MetricsEndpoints`, `JwtAuthMiddleware`, `RateLimitingMiddleware`, `DataSyncWorker` |

### 2. Frontend SPA (React) — PARTIALLY IMPLEMENTED ⚠

| Feature                            | Status                                                                         |
| ---------------------------------- | ------------------------------------------------------------------------------ |
| Vite + React + TypeScript scaffold | ✓ Created                                                                      |
| API type definitions (`types.ts`)  | ✓ `Tag`, `SensorRecord`, `MetricPoint`, `HealthStatus`, `AlarmSummary`, etc.   |
| API client (`client.ts`)           | ✓ Type-safe fetch wrapper                                                      |
| Settings Page (`SettingsPage.tsx`) | ✓ Full CRUD UI (endpoints, MQTT, OPC UA, retention, tags table, import/export) |
| Dashboard (`DashboardPage.tsx`)    | ⚠ Placeholder — shows Real-time, History, Alarms, Sync, Metrics cards          |
| Alarms Page                        | ⚠ Placeholder                                                                  |
| Diagnostics Page                   | ⚠ Placeholder                                                                  |
| Sync Page                          | ⚠ Placeholder                                                                  |
| Layout (`App.tsx`)                 | ✓ Collapsible sidebar (Dashboard, Tags, Alarms, Diagnostics, Sync, Settings)   |
| CEO Dashboard                      | ✗ Not started                                                                  |

### 3. DevOps & Containerization — PARTIALLY IMPLEMENTED ⚠

| Component                | Status                                                                  |
| ------------------------ | ----------------------------------------------------------------------- |
| `docker-compose.yml`     | ✓ Multi-service: edge-gateway, opc-plc, mosquitto, cloudflared          |
| `Dockerfile`             | ✓ Multi-stage (SDK → Chiseled runtime-deps), Native AOT                 |
| `Dockerfile.dev`         | ✓ Created today — non-AOT, aspnet:8.0 runtime, shell + curl healthcheck |
| Cloudflare Tunnel config | ✓ Template (`config.yml.example`) + profile-based compose service       |
| Volumes                  | ✓ `edge-data`, `mosquitto-config`, `mosquitto-data`, `mosquitto-log`    |
| Bridge network           | ✓ `edge-net`                                                            |

---

## PART II — COMPREHENSIVE GAP ANALYSIS (4 Pillars)

### PILLAR 1: Core Protocol & Data Pipeline

| Gap                                       | Severity | Description                                                                                                                                                      |
| ----------------------------------------- | -------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **1.1 OPC UA SDK Integration Incomplete** | 🔴 HIGH  | `OpcUaAdapter.cs` is a wireframe — actual OPC UA client (OPCFoundation.NetStandard.Opc.Ua) subscription, reconnect, certificate management are TODO placeholders |
| **1.2 Modbus TCP/RTU Adapter Missing**    | 🔴 HIGH  | No Modbus protocol adapter exists — critical for 90% of industrial PLCs                                                                                          |
| **1.3 Tag Discovery Scanner**             | 🟡 MED   | Auto-discovery of tags from PLC networks not implemented                                                                                                         |
| **1.4 Deadband Unit Tests**               | 🟡 MED   | `DeadbandFilter` logic verified manually, no unit test coverage                                                                                                  |
| **1.5 Ingestion Backpressure**            | 🟢 LOW   | Channel bounded mode `Wait` works, but metrics/alerts when near capacity not surfaced                                                                            |
| **1.6 SparkplugB Payload Encoding**       | 🟢 LOW   | `SparkplugBEncoder` exists but not integrated into MQTT ingestion path                                                                                           |

### PILLAR 2: Data Persistence & Retention

| Gap                               | Severity | Description                                                                                        |
| --------------------------------- | -------- | -------------------------------------------------------------------------------------------------- |
| **2.1 Purge ACK Verification**    | 🟡 MED   | Watermarked ACK-based retention documented but PURGE with ACK sync to cloud target not fully wired |
| **2.2 SQLite Backup/Restore API** | 🟡 MED   | `BackupEndpoints.cs` exists but backup file streaming to client missing                            |
| **2.3 Database Vacuum/Analyze**   | 🟢 LOW   | Periodic SQLite maintenance (`VACUUM`, `ANALYZE`) not scheduled                                    |
| **2.4 WAL Checkpoint Tuning**     | 🟢 LOW   | WAL auto-checkpoint default (1000 pages) works, but no configurable threshold                      |

### PILLAR 3: React Frontend Implementation

| Gap                                  | Severity | Description                                                                                           |
| ------------------------------------ | -------- | ----------------------------------------------------------------------------------------------------- |
| **3.1 CEO/Executive Dashboard**      | 🔴 HIGH  | Zero-clutter KPI dashboard (OEE, Downtime, Energy) not started                                        |
| **3.2 Real-Time Live Tag View**      | 🔴 HIGH  | Dashboard placeholder shows static cards — no WebSocket/SSE live data feed                            |
| **3.3 Real-Time Alarm Center**       | 🔴 HIGH  | Alarm page is placeholder — no live alarm stream, acknowledge mechanism                               |
| **3.4 Bulk Excel Import/Export**     | 🟡 MED   | Settings page has import/export buttons with `BulkTagUploadModal` but no `xlsx`/`csv` parsing backend |
| **3.5 Tag Discovery Scanner UI**     | 🟡 MED   | No UI to trigger network PLC scan                                                                     |
| **3.6 Diagnostics / System Logs UI** | 🟡 MED   | Placeholder — no live log streaming, channel health metrics                                           |
| **3.7 Mobile Responsive Layout**     | 🟡 MED   | Basic layout exists but not tested below 768px                                                        |
| **3.8 Auth UI (Login/SSO)**          | 🟢 LOW   | `JwtAuthMiddleware` exists but login page not built                                                   |

### PILLAR 4: Production Engineering

| Gap                                   | Severity | Description                                                                                                                                                                 |
| ------------------------------------- | -------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **4.1 Native AOT Incompatibility**    | 🔴 HIGH  | OPC UA SDK (OPCFoundation.NetStandard.Opc.Ua) uses heavy reflection — will fail Native AOT trimming. Need to configure `rd.xml` or use `aspnet:8.0` runtime for OPC UA path |
| **4.2 Chiseled Healthcheck**          | 🟡 MED   | Production Dockerfile uses `runtime-deps:8.0-noble-chiseled-arm64v8` with no shell → no `CMD-SHELL` healthcheck. Workaround: TCP port check or external monitoring          |
| **4.3 Docker Compose Dependencies**   | 🟡 MED   | `service_healthy` on opc-plc fails (no curl in image), blocking edge-gateway startup                                                                                        |
| **4.4 Process Watchdog / Supervisor** | 🟡 MED   | No external watchdog (systemd, supervisord) to restart gateway on crash                                                                                                     |
| **4.5 Log Rotation**                  | 🟢 LOW   | Console logging only — no file-based structured logging with rotation                                                                                                       |
| **4.6 Metrics Export (Prometheus)**   | 🟢 LOW   | `MetricsEndpoints.cs` returns JSON — no Prometheus scrape endpoint                                                                                                          |
| **4.7 Integration / E2E Tests**       | 🟡 MED   | No integration tests for OPC UA → Ingestion → SQLite → API pipeline                                                                                                         |
| **4.8 CI/CD Pipeline**                | 🟢 LOW   | No GitHub Actions / GitLab CI for multi-arch ARM64/x64 Docker builds                                                                                                        |

---

## PART III — REACT UI TECH STACK RECOMMENDATION

### Selected Stack

| Component                | Choice                           | Rationale                                                                                                       |
| ------------------------ | -------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| **Framework**            | React 18 + TypeScript            | Already scaffolded with Vite                                                                                    |
| **Build Tool**           | Vite 6                           | Fast HMR, optimized production builds (~90KB gzip SPA)                                                          |
| **CSS Framework**        | Tailwind CSS 4                   | Utility-first, tiny production CSS (~5KB with PurgeCSS)                                                         |
| **UI Component Library** | **Shadcn/ui** (Radix primitives) | Copy-paste components, no npm dependency, tree-shakeable, accessible (WCAG AA), excellent dark mode support     |
| **Charts / KPIs**        | **Recharts**                     | Lightweight (~250KB), composable, real-time animation, excellent for OEE/Downtime dashboards                    |
| **Data Tables**          | **TanStack Table v8**            | Headless, 10KB gzip, sorting, filtering, pagination — essential for Tag Management                              |
| **Real-Time Updates**    | **Server-Sent Events (SSE)**     | Simpler than WebSocket, unidirectional (server→client), native EventSource API, works through Cloudflare Tunnel |
| **File Import/Export**   | **SheetJS (xlsx)** + fetch       | Client-side Excel parsing, backend endpoint for bulk insert                                                     |
| **State Management**     | React Context + useReducer       | No Redux needed for dashboard-level state; use `TanStack Query` for server-state caching                        |

### Serving Strategy

- **Production:** Vite builds static assets (`index.html`, JS, CSS bundles) → copied to `EdgeGateway.Host/wwwroot/` → served by .NET Kestrel via `app.UseDefaultFiles()` + `app.UseStaticFiles()` (already configured in `Program.cs`)
- **Development:** `npm run dev` on port 5173 with Vite proxy to backend on port 8080

---

## PART IV — PHASED DEVELOPMENT ROADMAP

### PHASE 0: STABILIZATION & E2E VERIFICATION (Week 1)

**Goal:** Fix all docker-compose issues, verify full OPC UA → Ingestion → SQLite → API → React pipeline.

- [ ] **0.1** Fix `opc-plc` healthcheck: Remove shell-based healthcheck, use TCP port probe `["CMD", "true"]` or remove and use `service_started`
- [ ] **0.2** Fix `edge-gateway` chiseled healthcheck: Replace with `HEALTHCHECK NONE` or use `Dockerfile.dev` for now
- [ ] **0.3** Remove `depends_on: condition: service_healthy` for opc-plc; use `service_started` with retry logic in OpcUaAdapter
- [ ] **0.4** Build & run full stack: `docker compose up -d --build`
- [ ] **0.5** Verify OPC UA tag ingestion: `docker logs edge-gateway | grep "IngestionWorker"`
- [ ] **0.6** Verify API endpoints: `curl localhost:8080/health`, `curl localhost:8080/api/v1/tags`
- [ ] **0.7** Verify React SPA loads at `http://localhost:8080`
- [ ] **0.8** Add `.gitignore` entries for `node_modules/`, `frontend/dist/`, `.env.local`

### PHASE 1: BACKEND GAP CLOSURE (Week 2–3)

**Goal:** Complete OPC UA adapter, add Modbus, implement Tag Discovery backend.

- [ ] **1.1** **OPC UA Adapter — Real Implementation**
  - Install NuGet: `OPCFoundation.NetStandard.Opc.Ua` v1.5.x
  - Implement `CreateSessionAsync`, `CreateSubscriptionAsync`, `MonitoredItem` callbacks
  - Certificate management (self-signed acceptance for testing)
  - Auto-reconnect with exponential backoff
  - Wire to `IngestionWorker.Writer`

- [ ] **1.2** **Modbus TCP Adapter**
  - Install NuGet: `NModbus` or `FluentModbus`
  - Implement `ModbusAdapter : IProtocolAdapter`
  - Support holding registers, coils, input registers
  - Configurable poll interval, per-device

- [ ] **1.3** **Tag Discovery Scanner**
  - `TagDiscoveryService` — background service that scans OPC UA server address space
  - `POST /api/v1/tags/discover` endpoint with `{ "protocol": "opcua", "endpoint": "opc.tcp://..." }`
  - Returns list of discovered nodes with `NodeId`, `DisplayName`, `DataType`

- [ ] **1.4** **Bulk Tag Import Endpoint**
  - `POST /api/v1/tags/bulk` — accept JSON array of `TagDefinition`
  - Transactional insert into SQLite
  - `POST /api/v1/tags/export` — return JSON/CSV of all tags

- [ ] **1.5** **Unit Tests for Core Pipeline**
  - `DeadbandFilterTests` (value change, percentage, absolute)
  - `IngestionWorkerTests` (channel backpressure, batch flush)
  - `AlarmEngineTests` (threshold breach, hysteresis)

### PHASE 2: FRONTEND — TECHNICAL USER PANEL (Week 4–5)

**Goal:** Fully functional Tag Management, live diagnostics, real-time tag view.

- [ ] **2.1** **Live Tag View (Real-Time Dashboard)**
  - SSE endpoint `GET /api/v1/tags/stream` — emits `TagValue` updates
  - `useEventSource` hook → `TagLiveTable` component with TanStack Table
  - Color-coded value changes (green=rise, red=fall, gray=no-change)
  - Auto-scroll, filter by tag name

- [ ] **2.2** **Tag Discovery Scanner UI**
  - "Discover Tags" wizard: select protocol, enter endpoint, scan button
  - Results table with checkboxes to select tags for import
  - "Import Selected" → `POST /api/v1/tags/bulk`

- [ ] **2.3** **Bulk Excel Import/Export UI**
  - Drag-and-drop `.xlsx` / `.csv` upload zone
  - SheetJS client-side parse with preview table
  - "Upload" → `POST /api/v1/tags/bulk`
  - Export: `GET /api/v1/tags/export?format=csv` download

- [ ] **2.4** **Live Diagnostics & System Logs**
  - SSE endpoint `GET /api/v1/diagnostics/stream`
  - `DiagnosticsPage`: channel health gauges, CPU/memory, disk usage, connection status
  - Log viewer with severity filter, search, auto-scroll

- [ ] **2.5** **Alarm Center — Real-Time**
  - SSE endpoint `GET /api/v1/alarms/stream`
  - `AlarmsPage`: real-time alarm table, severity badges (Critical/Warning/Info)
  - Acknowledge button → `POST /api/v1/alarms/{id}/acknowledge`
  - Sound notification for critical alarms (configurable)

### PHASE 3: FRONTEND — CEO/EXECUTIVE DASHBOARD (Week 6)

**Goal:** Beautiful, zero-clutter, mobile-responsive executive KPI dashboard.

- [ ] **3.1** **Executive Dashboard Layout**
  - Full-width hero section with company logo, gateway status indicator (green/yellow/red dot)
  - Grid layout: 4 KPI cards top row, charts bottom row
  - Dark/light mode toggle (persisted to localStorage)

- [ ] **3.2** **KPI Cards**
  - **OEE (Overall Equipment Effectiveness):** Gauge chart (Recharts `RadialBarChart`) — Availability × Performance × Quality
  - **Critical Downtime Tracker:** Today's downtime minutes, trend sparkline (last 7 days)
  - **Energy Consumption:** kWh today, cost estimate, trend bar chart
  - **Active Alarms:** Count with severity breakdown (critical/warning), click to expand

- [ ] **3.3** **Real-Time KPI Data Pipeline**
  - Backend aggregate queries: OEE from production counts, downtime from state changes
  - SSE endpoint `GET /api/v1/kpis/stream` — pre-aggregated KPI updates every 5 seconds
  - Client-side `useEventSource` with smooth counter animations

- [ ] **3.4** **Mobile Responsive Design**
  - Responsive grid: 4 columns on desktop, 2 on tablet, 1 on mobile
  - Collapsible KPI detail cards
  - Touch-friendly swipe to refresh

- [ ] **3.5** **CEO Notification Center**
  - Bell icon with unread count badge
  - Dropdown: last 10 critical alarms with timestamp
  - Click navigates to full alarm detail (read-only)

### PHASE 4: PRODUCTION HARDENING (Week 7–8)

**Goal:** Native AOT compatibility resolution, CI/CD, monitoring, security.

- [ ] **4.1** **Native AOT Strategy**
  - Option A: Use `aspnet:8.0` runtime (not chiseled) for OPC UA path — 200MB image vs 50MB but works
  - Option B: Create `rd.xml` with all OPC UA types, test AOT trimming
  - Recommend: **Separate gateway into two processes**: data-plane (AOT, slim, modbus only) + control-plane (JIT, full OPC UA)
  - Document decision in `docs/AOT_STRATEGY.md`

- [ ] **4.2** **Systemd Watchdog Integration**
  - `GatewayHealthService` — periodic file touch `/tmp/gateway.health`
  - Systemd unit file with `WatchdogSec=30s`
  - `appsettings.json`: `"Watchdog": { "Enabled": true, "Interval": "00:00:10" }`

- [ ] **4.3** **Structured Logging & Rotation**
  - Serilog with file sink: `/data/logs/edgegateway-{Date}.json`
  - Rotate daily, retain 30 days, compress archives
  - Console output for Docker logs

- [ ] **4.4** **Prometheus Metrics Endpoint**
  - `GET /metrics` — Prometheus text format
  - Counters: `edgegateway_tags_ingested_total`, `edgegateway_batches_flushed_total`
  - Gauges: `edgegateway_channel_pending`, `edgegateway_sqlite_wal_size_bytes`
  - Histograms: `edgegateway_ingestion_latency_seconds`

- [ ] **4.5** **CI/CD Pipeline**
  - GitHub Actions workflow:
    - Build & test on PR
    - Multi-arch Docker build (linux/arm64, linux/amd64) on merge to main
    - Push to GitHub Container Registry `ghcr.io/org/edgegateway:latest`

- [ ] **4.6** **Security Hardening**
  - JWT token refresh endpoint with refresh token rotation
  - Rate limiting: 100 req/min per IP for API, 10 req/min for auth
  - HTTPS via Cloudflare Tunnel (already planned) — no cert management on edge
  - API key for M2M / SCADA integration

### PHASE 5: ADVANCED FEATURES & POLISH (Week 9+)

**Goal:** Data sync, backup/restore, advanced analytics.

- [ ] **5.1** **Cloud Sync Dashboard**
  - Real-time sync status per target
  - Manual trigger: `POST /api/v1/sync/trigger`
  - Sync history table with status (success/failed/pending), records count, duration

- [ ] **5.2** **Backup & Restore UI**
  - "Create Backup" button → `POST /api/v1/backups` → download `.db` file
  - "Restore" with file upload → `POST /api/v1/backups/restore`
  - Backup schedule configuration

- [ ] **5.3** **Historical Data Explorer**
  - Date range picker, tag selector
  - `GET /api/v1/tags/{tagId}/history?from=&to=`
  - Time-series line chart (Recharts), export to CSV

- [ ] **5.4** **User Management**
  - Admin user CRUD
  - Role-based access: Admin (full), Operator (setup), Viewer (dashboard only)
  - JWT claims include role

---

## PART V — RISK REGISTER

| Risk                                             | Impact  | Mitigation                                                                           |
| ------------------------------------------------ | ------- | ------------------------------------------------------------------------------------ |
| OPC UA SDK incompatible with Native AOT          | 🔴 High | Use `aspnet:8.0` runtime for control-plane, keep data-plane AOT                      |
| Chiseled images lack debugging tools on device   | 🟡 Med  | Provide `Dockerfile.debug` variant with shell + tools                                |
| macOS M1 Docker → ARM Linux binary compat issues | 🟡 Med  | CI build on native ARM64 runner (self-hosted RPi)                                    |
| Frontend bundle size growth                      | 🟢 Low  | Vite code-splitting, lazy-load pages, PurgeCSS                                       |
| 10K tags at 1K/sec overwhelm SQLite              | 🟡 Med  | Benchmark with real load; consider WAL2 mode, memory journal, or LiteDB escape hatch |

---

## APPENDIX: FILE TREE REFERENCE

```
EdgeGateway/
├── docker-compose.yml              # Multi-service orchestration
├── docker-compose.override.yml     # Dev overrides (non-AOT, curl healthcheck)
├── EdgeGateway.sln                 # .NET solution
├── global.json                     # SDK version pin
├── .clinerules                     # Cline AI instructions
├── cloudflared/
│   └── config.yml.example          # Cloudflare Tunnel template
├── docs/
│   └── GAP_ANALYSIS_AND_ROADMAP.md # THIS DOCUMENT
├── simulator/
│   └── factory_simulator.py        # Factory floor simulator
├── frontend/
│   ├── package.json
│   ├── vite.config.ts
│   ├── tailwind.config.js
│   ├── index.html
│   └── src/
│       ├── App.tsx                 # Layout + router
│       ├── main.tsx                # Entry point
│       ├── index.css               # Tailwind imports
│       ├── api/
│       │   ├── client.ts           # Type-safe fetch client
│       │   └── types.ts            # TypeScript interfaces
│       ├── components/
│       │   └── Layout.tsx          # Sidebar navigation
│       └── pages/
│           ├── DashboardPage.tsx   # Placeholder
│           ├── SettingsPage.tsx    # Full CRUD + import/export
│           ├── AlarmsPage.tsx      # Placeholder
│           ├── DiagnosticsPage.tsx # Placeholder
│           └── SyncPage.tsx        # Placeholder
└── src/
    ├── EdgeGateway.Core/
    │   ├── Abstractions/           # 11 interfaces
    │   ├── Models/                 # 10 domain models
    │   └── Filters/                # DeadbandFilter
    ├── EdgeGateway.Infrastructure.Sqlite/
    │   ├── SqliteBatchWriter.cs
    │   ├── SqliteMigrator.cs
    │   ├── SqliteMonitoringService.cs
    │   ├── SqliteTagRepository.cs
    │   ├── SqliteSyncStatusRepository.cs
    │   └── SqliteRowDtos.cs        # Dapper AOT row types
    ├── EdgeGateway.Infrastructure.Retention/
    │   ├── DiskMonitor.cs
    │   └── PurgeBackgroundService.cs
    └── EdgeGateway.Host/
        ├── Program.cs              # App builder + DI
        ├── Dockerfile              # Production (AOT + Chiseled)
        ├── Dockerfile.dev          # Development (JIT + aspnet)
        ├── wwwroot/                # Vite build output
        ├── Workers/
        │   ├── IngestionWorker.cs
        │   └── DataSyncWorker.cs
        ├── Adapters/
        │   ├── AdapterHostedService.cs
        │   ├── OpcUaAdapter.cs
        │   ├── MqttTestAdapter.cs
        │   └── SparkplugBEncoder.cs
        ├── Api/
        │   ├── ApiEndpoints.cs
        │   ├── BackupEndpoints.cs
        │   ├── MetricsEndpoints.cs
        │   ├── JwtAuthMiddleware.cs
        │   ├── RateLimitingMiddleware.cs
        │   └── EdgeJsonContext.cs
        ├── Alarm/
        │   └── AlarmEngine.cs
        └── Config/
            ├── RuntimeConfig.cs
            └── RuntimeConfigStore.cs
```

---

**End of Document.** Ready for Phase 0 execution upon user confirmation.
