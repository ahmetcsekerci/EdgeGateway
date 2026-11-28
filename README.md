# EdgeGateway

**[Open the live demo →](http://edgegateway.duckdns.org/)**

Explore a running industrial plant simulation, including live telemetry, dashboards, alarms and SCADA screens.

| Demo username | Demo password |
| --- | --- |
| `demo-admin` | `EdgeGatewayDemo!2026` |

This is a shared portfolio demo with simulated equipment and data. The demo credentials are intentionally public.

EdgeGateway is a self-hosted industrial edge platform and lightweight SCADA/operations application. It connects OPC UA, Modbus TCP/RTU, MQTT and Sparkplug B equipment to local ingestion, historian, alarms, HMI, maintenance, OEE, reporting and advisory analytics workflows.

The modular monolith is designed to keep collecting locally when upstream services or optional intelligence providers are unavailable. Control actions are authenticated, authorized, audited and fail closed; AI is advisory-only and cannot write to devices.

## Quick start

Requirements: Docker Engine with Compose, or .NET 8 and Node.js 22 for source builds.

```bash
docker compose up --build
```

Open `http://127.0.0.1:8080`. Before production use, supply a unique `Jwt__Secret` (at least 32 random characters), configure users/certificates, commission each adapter, and validate backup/recovery procedures. See the [installation guide](docs/INSTALLATION.md) and [security guide](docs/SECURITY_HARDENING.md).

## Capabilities

- Multi-instance industrial protocol adapters with diagnostics and commissioning evidence.
- Quality/provenance-aware local historian, alarms and bounded trends.
- Process visualization, kiosk runtime and audited select-before-operate controls.
- Work-order, incident, OEE, energy, reliability-analysis and reporting workflows.
- Evidence-cited Operations Advisor with advisory-only provider fallback and mandatory human review boundaries.
- Verified hot backups plus Admin-only preflight → stage → execute recovery, restart-bound restore and verified rollback artifacts.
- Tamper-evident local recovery audit ledger with actor, plan, SHA-256, reason and outcome evidence.
- Signed portable configuration export, target/schema/secret preflight, staging, semantic change planning and restart-bound DB-backed activation.
- HA fencing and durable store-and-forward synchronization.
- Fleet-heartbeat foundations (not a fleet-management runtime).
- Optional layout/anomaly assistance; intelligence providers are not part of the process-control authority chain.

## Documentation

- [Architecture](docs/ARCHITECTURE.md) · [deployment](docs/DEPLOYMENT.md) · [installation](docs/INSTALLATION.md)
- [Commissioning](docs/COMMISSIONING.md) · [backup and restore](docs/BACKUP_RESTORE.md) · [upgrade and rollback](docs/UPGRADE_ROLLBACK.md)
- [Security hardening](docs/SECURITY_HARDENING.md) · [vulnerability reporting](SECURITY.md) · [troubleshooting/support](docs/SUPPORT.md) · [release/support policy](docs/RELEASE_SUPPORT_POLICY.md)

## Honest operational limits

This is not a safety PLC, safety instrumented system, or deterministic real-time controller. Recovery and signed-configuration deployment are implemented as restart-bound workflows so the running process is never left on a partially applied database configuration; they still require site-specific commissioning and recovery-time evidence before a production claim.

Signed configuration activation supports coordinated DB-backed changes, runtime `config.json` settings, and Published SCADA engineering revisions. Removed active identities are deactivated and recorded as auditable retirements rather than physically deleted; SCADA content passes through the target's local Draft → Validated → Published lifecycle. A crash-recoverable journal and verified pre-activation database/runtime artefacts restore both persistence layers after an interrupted or failed commit. Target-side passwords are never packaged; required credentials must already exist on the destination and are preserved during activation.

HA fencing is implemented, but only standalone Level 0 operation is currently claimed; higher availability levels still require field failure evidence. Fleet foundations and AI do not provide remote PLC control. Validate device behavior, retention sizing, certificate policy, rollback behavior and recovery time against the plant's risk assessment before production use.

## Local development gates

```bash
dotnet restore EdgeGateway.sln
dotnet build EdgeGateway.sln --configuration Release --no-restore
dotnet test tests/EdgeGateway.Core.Tests/EdgeGateway.Core.Tests.csproj --configuration Release
npm --prefix frontend ci && npm --prefix frontend run lint && npm --prefix frontend run build
./scripts/ci/integration-smoke.sh
./scripts/ci/failure-smoke.sh
```

Operational release, platform, lifecycle, vulnerability-response, and support baselines are defined in the [release/support policy](docs/RELEASE_SUPPORT_POLICY.md). Commercial licensing and contract approval remain explicit product-owner and legal decisions before redistribution or field sale.
