# EdgeGateway

EdgeGateway is a self-hosted industrial edge platform and lightweight SCADA/operations application. It connects OPC UA, Modbus TCP/RTU, MQTT and Sparkplug B equipment to local ingestion, historian, alarms, HMI, maintenance, OEE, reporting and advisory analytics workflows.

The modular monolith is designed to keep collecting locally when upstream services or optional intelligence providers are unavailable. Control actions are authenticated, authorized, audited and fail closed; AI is advisory-only and cannot write to devices.

## Quick start

Requirements: Docker Engine with Compose, or .NET 8 and Node.js 24 for source builds.

```bash
docker compose up --build
```

Open `http://localhost:8080`. Before production use, supply a unique `Jwt__Secret` (at least 32 random characters), configure users/certificates, commission each adapter, and validate backup/recovery procedures. See the [installation guide](docs/INSTALLATION.md) and [security guide](docs/SECURITY_HARDENING.md).

## Capabilities

- Multi-instance industrial protocol adapters with diagnostics and commissioning evidence.
- Quality/provenance-aware local historian, alarms and bounded trends.
- Process visualization, kiosk runtime and audited select-before-operate controls.
- Work-order, OEE, energy and reporting workflows; incident and reliability-analysis domain foundations are not yet runtime features.
- HA fencing and durable store-and-forward synchronization.
- Fleet-heartbeat and signed configuration-package foundations (not a fleet-management runtime).
- Optional layout/anomaly assistance; the evidence-based Operations Advisor remains a foundation only.

## Documentation

- [Architecture](docs/ARCHITECTURE.md) · [deployment](docs/DEPLOYMENT.md) · [installation](docs/INSTALLATION.md)
- [Commissioning](docs/COMMISSIONING.md) · [backup and restore](docs/BACKUP_RESTORE.md) · [upgrade and rollback](docs/UPGRADE_ROLLBACK.md)
- [Security hardening](docs/SECURITY_HARDENING.md) · [troubleshooting/support](docs/SUPPORT.md) · [release policy](docs/RELEASE_SUPPORT_POLICY.md)

## Honest operational limits

This is not a safety PLC, safety instrumented system, or deterministic real-time controller. Runtime backup endpoints are not yet converged with the separate validation primitives, and restore is not yet a staged rollback-capable workflow. HA fencing is implemented, but only standalone Level 0 operation is currently claimed; higher availability levels still require field failure evidence. Fleet foundations and AI do not provide remote PLC control. Validate device behavior, retention sizing, certificate policy and recovery time against the plant's risk assessment before production use.

## Development gates

```bash
dotnet restore EdgeGateway.sln
dotnet build EdgeGateway.sln --configuration Release --no-restore
dotnet test tests/EdgeGateway.Core.Tests/EdgeGateway.Core.Tests.csproj --configuration Release
npm --prefix frontend ci && npm --prefix frontend run lint && npm --prefix frontend run build
./scripts/ci/integration-smoke.sh
./scripts/ci/failure-smoke.sh
```

Licensed and supported according to the repository license and [release/support policy](docs/RELEASE_SUPPORT_POLICY.md).
