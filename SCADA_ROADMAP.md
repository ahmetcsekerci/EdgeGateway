# EdgeGateway — Product Roadmap & Gap Analysis

> Last updated: 2026-08-03
> Status: Phase 1 — Production Hardening (In Progress)

---

## Quick Reference — Priority Matrix

```
                    HIGH IMPACT              LOW IMPACT
HIGH URGENCY   ██ PHASE 1 (AOT,retry)  │  PHASE 4 (Alarms UI)
               ██ PHASE 2 (CEO,Import) │
               ██ PHASE 3 (Modbus)     │
               ─────────────────────────│───────────────────────
LOW URGENCY    ██ PHASE 5 (Sync,Purge) │  PHASE 6 (PWA,Theme)
               ██ PHASE 6 (Tests,CI)   │  PHASE 7 (OTA,ML)
```

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────┐
│                  Docker Compose                      │
│  ┌──────────┐  ┌──────────┐  ┌───────────────────┐  │
│  │  opc-plc  │  │ mosquitto │  │  edge-gateway      │  │
│  │ (OPC UA) │  │  (MQTT)  │  │  .NET 8 AOT +      │  │
│  │  :50000   │  │  :1883   │  │  React SPA :8080   │  │
│  └──────────┘  └──────────┘  └───────────────────┘  │
│                                    │                │
│                              cloudflared (ZTNA)     │
│                              (optional, portless)   │
└─────────────────────────────────────────────────────┘
```

## What's Fully Implemented ✅

- **Core Engine**: DataPoint, SensorRecord, TagDefinition, TagSnapshot, TagValue, Quality models
- **Ingestion Pipeline**: `System.Threading.Channels<T>`, `IngestionWorker` batched processing
- **Deadband Filter**: Configurable Change-of-State filter (default 0.5%)
- **SQLite (WAL)**: `SqliteBatchWriter`, `SqliteMigrator`, `SqliteTagRepository`, `SqliteMonitoringService`
- **Retention/Purge**: `DiskMonitor` + `PurgeBackgroundService` dual-threshold (time + disk %)
- **SignalR Telemetry**: Real-time broadcast at 250ms batches via WebSocket
- **JWT Auth**: Bearer token with production secret enforcement
- **Serilog**: Structured logging, daily rolling, 30-day retention
- **OPC UA Adapter**: Subscription-based, reconnect logic, opc-plc simulator
- **MQTT Adapter**: mosquitto integration, topic-based data feed
- **Alarm Engine**: `AlarmEngine`, `AlarmEvaluatorService`, SMTP notifications
- **SCADA/HMI**: Layout designer persistence, kiosk mode
- **KPI Engines**: OEE, Energy consumption calculations
- **Tag Discovery Scanner**: OPC UA/MQTT topology scan
- **AI Layout Generation**: DeepSeek LLM + heuristic fallback + prompt injection hardening
- **Frontend**: Vite 5 + React 18 + TypeScript 5 + Tailwind CSS + shadcn/ui
- **Docker**: Multi-stage build (Node → .NET SDK → Chiseled runtime), ARM64+AMD64

## Gap Analysis — 4 Pillars

### Pillar 1: Core Protocol & Data Pipeline

| #   | Gap                                                | Priority |
| --- | -------------------------------------------------- | -------- |
| 1.1 | Modbus TCP/RTU Adapter not implemented             | P0       |
| 1.2 | OPC UA certificate trust store management          | P1       |
| 1.3 | Bounded channel backpressure (unbounded could OOM) | P1       |
| 1.4 | Modbus slave simulator for integration testing     | P2       |

### Pillar 2: Data Persistence & Retention

| #   | Gap                                                    | Priority |
| --- | ------------------------------------------------------ | -------- |
| 2.1 | Purge engine needs sync-target ACK watermarking        | P1       |
| 2.2 | Scheduled automatic SQLite backup to NAS/S3            | P1       |
| 2.3 | Dapper.AOT source-gen compatibility audit (Native AOT) | P0       |
| 2.4 | SQLite connection resiliency (busy timeout, retry)     | P2       |

### Pillar 3: React Frontend

| #   | Gap                                             | Priority |
| --- | ----------------------------------------------- | -------- |
| 3.1 | Tag Auto-Discovery UI wizard flow               | P0       |
| 3.2 | Excel (.xlsx/.csv) import/export                | P0       |
| 3.3 | CEO/Executive Dashboard route (/executive)      | P0       |
| 3.4 | Real-time Alarm Notification Center with toasts | P1       |
| 3.5 | Mobile responsiveness audit (tablet + phone)    | P1       |
| 3.6 | Dark/Light theme toggle                         | P2       |
| 3.7 | Progressive Web App (PWA) offline support       | P2       |

### Pillar 4: Production Engineering

| #   | Gap                                                     | Priority |
| --- | ------------------------------------------------------- | -------- |
| 4.1 | Systemd watchdog service unit file                      | P1       |
| 4.2 | Docker container log rotation config                    | P1       |
| 4.3 | App-level retry with exponential backoff                | P1       |
| 4.4 | Grafana dashboard template for fleet monitoring         | P2       |
| 4.5 | GitHub Actions CI/CD pipeline                           | P2       |
| 4.6 | OTA update strategy (A/B partitions)                    | P3       |
| 4.7 | Security hardening (API key rotation, audit log)        | P2       |
| 4.8 | Testing infrastructure (xUnit, integration, benchmarks) | P1       |

---

## Phased Development Roadmap

### PHASE 1 — Production Hardening (Week 1-2)

| Task                                                              | Effort |
| ----------------------------------------------------------------- | ------ |
| 1.1 Audit Dapper.AOT source-gen compatibility under Native AOT    | 3d     |
| 1.2 Bounded channel capacity in IngestionWorker with backpressure | 1d     |
| 1.3 App-level retry with exp backoff for SQLite/OPC UA            | 2d     |
| 1.4 Verify /health + /ready endpoints, Docker healthcheck         | 1d     |
| 1.5 Docker log rotation config on all services                    | 0.5d   |
| 1.6 Native AOT build verification on ARM64                        | 2d     |

### PHASE 2 — Frontend Critical Features (Week 3-4)

| Task                                                                    | Effort |
| ----------------------------------------------------------------------- | ------ |
| 2.1 Tag Discovery UI wizard (scan → preview → bulk import)              | 3d     |
| 2.2 Excel Import backend endpoint (EPPlus/ClosedXML)                    | 2d     |
| 2.3 Excel Import frontend (drag-drop, preview grid, column mapping)     | 2d     |
| 2.4 Tag Export to .xlsx download                                        | 1d     |
| 2.5 Executive Dashboard route (/executive): KPI cards + alarms + trends | 4d     |

### PHASE 3 — Protocol Expansion (Week 5-6)

| Task                                                         | Effort |
| ------------------------------------------------------------ | ------ |
| 3.1 Modbus TCP adapter (NModbus, port 502, register mapping) | 4d     |
| 3.2 Modbus RTU adapter (serial, auto-baud)                   | 2d     |
| 3.3 Modbus simulator container for testing                   | 1d     |
| 3.4 OPC UA security hardening (cert trust store, CRL)        | 2d     |
| 3.5 Protocol adapter health monitoring UI                    | 2d     |

### PHASE 4 — Alarm & Notification Center (Week 7)

| Task                                                                 | Effort |
| -------------------------------------------------------------------- | ------ |
| 4.1 Alarm Notification Center UI (real-time toasts, severity colors) | 3d     |
| 4.2 Alarm history page with filters and CSV export                   | 2d     |
| 4.3 Browser notification API for critical alarms                     | 1d     |
| 4.4 Email notification configuration UI                              | 1d     |

### PHASE 5 — Data Lifecycle & Sync (Week 8)

| Task                                                      | Effort |
| --------------------------------------------------------- | ------ |
| 5.1 NAS/SMB sync target implementation with ACK watermark | 3d     |
| 5.2 S3-compatible object storage sync target              | 2d     |
| 5.3 Purge engine watermark integration                    | 2d     |
| 5.4 Scheduled SQLite backup with integrity verification   | 2d     |
| 5.5 Backup restore endpoint                               | 1d     |

### PHASE 6 — Production Operations (Week 9-10)

| Task                                                                               | Effort |
| ---------------------------------------------------------------------------------- | ------ |
| 6.1 Systemd unit file for Docker Compose on ARM Linux                              | 1d     |
| 6.2 Grafana dashboard template for Prometheus metrics                              | 2d     |
| 6.3 GitHub Actions CI/CD multi-arch                                                | 2d     |
| 6.4 xUnit test project (Deadband, TagClassifier, BatchWriter, Purge, AI Validator) | 4d     |
| 6.5 Integration test project (docker-compose fixtures)                             | 3d     |
| 6.6 BenchmarkDotNet ingestion pipeline throughput                                  | 2d     |
| 6.7 PWA implementation (service worker, manifest)                                  | 2d     |
| 6.8 Dark/Light theme toggle                                                        | 1d     |

### PHASE 7 — Advanced Features (Future)

- OTA update mechanism (signed manifests, A/B partitions)
- Multi-gateway fleet management cloud dashboard
- Edge-to-cloud data replication with conflict resolution
- ML-based anomaly detection at the edge
- IEC 61850 / DNP3 protocol adapters for substation
