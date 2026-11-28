# EdgeGateway

**[Open the live demo ↗](http://edgegateway.duckdns.org/)** · Use Cmd/Ctrl-click to keep GitHub open in another tab.

| Demo username | Demo password |
| --- | --- |
| `demo-admin` | `EdgeGatewayDemo!2026` |

The demo runs a simulated industrial plant. It is a shared portfolio environment; its administrator credentials are intentionally public.

Published for **recruitment and technical review** under a [limited evaluation license](LICENSE). Other uses require prior written permission. Use the shared demo with simulated data only; do not upload personal data, real credentials or plant information.

## What it does

EdgeGateway collects data from industrial equipment, stores it locally, and gives operators one place to monitor the process, investigate alarms and manage maintenance.

It is a self-hosted application built with **ASP.NET Core 8, React, TypeScript and SQLite**. The included plant simulator lets you explore it without a PLC or other physical equipment.

| Area | Examples |
| --- | --- |
| Connectivity | OPC UA, Modbus TCP/RTU, MQTT and Sparkplug B adapters; discovery and connection diagnostics |
| Monitoring | Live values, historical trends, alarms and process dashboards |
| SCADA | Visual screen designer, reusable widgets and operator controls |
| Operations | Work orders, incidents, OEE, energy monitoring and scheduled reports |
| Administration | User roles, audit records, backups and configuration import/export |
| Optional AI | Layout assistance and operational advice through DeepSeek; advice cannot issue device commands |

Local collection is designed to continue when optional upstream services are unavailable. Device writes require authorization and pass through the application's control checks and audit trail.

## Run the local demo

Install Docker with the Compose plugin, then run:

```bash
git clone https://github.com/ahmetcsekerci/EdgeGateway.git
cd EdgeGateway
cp .env.example .env
docker compose up -d --build --wait
```

Open **http://127.0.0.1:8080** and use the demo account above. The stack includes the gateway, HAProxy, an MQTT broker and a plant simulator. Published ports bind to loopback by default.

No AI key is required. Leave `DEEPSEEK_API_KEY` blank to use the layout generator's built-in fallback. Other provider-dependent features require a configured provider.

`docker compose down` stops the stack and keeps its data. **`docker compose down -v` deletes the stack's persistent volumes.**

For source development, installation options and production-oriented configuration, see [Installation](docs/INSTALLATION.md).

## How the repository is organized

| Path | Responsibility |
| --- | --- |
| `src/EdgeGateway.Core` | Domain models, interfaces and rules |
| `src/EdgeGateway.Host` | ASP.NET API, protocol adapters and application services |
| `src/EdgeGateway.Infrastructure.Sqlite` | SQLite persistence and migrations |
| `src/EdgeGateway.Infrastructure.Retention` | History retention and cleanup |
| `frontend` | React UI, API clients and browser tests |
| `simulator/plant` | Correlated OPC UA, Modbus and MQTT test data |
| `tests` | Backend and qualification tests |
| `scripts` | Validation, operational checks and release tooling |

The frontend build generates `src/EdgeGateway.Host/wwwroot`. Generated bundles are excluded from version control; the Docker build generates and includes them automatically.

## Project status and limits

This is a portfolio and development project. Its live demo uses simulated equipment. It is **not a safety controller**, and the repository does not establish production certification, a supported commercial release or a service-level agreement.

Active/passive replication and recovery workflows are implemented, but their presence is not evidence of successful operation on a particular plant or device. Real equipment, certificate policies, capacity, endurance and recovery procedures still need deployment-specific validation.

The current .NET 8 target is out of upstream support; a supported-runtime migration remains an explicit [evaluation requirement](docs/PLATFORM_SUPPORT.md#runtime-lifecycle).

The shared public demo must stay isolated from real industrial equipment, private services and sensitive data. Use private administrator credentials and the explicit production overlay for any separate field evaluation.

## Documentation and review

Start with the [documentation index](docs/README.md), [architecture](docs/ARCHITECTURE.md) or [review and development guide](CONTRIBUTING.md).

- [Security controls](docs/SECURITY_HARDENING.md) · [reporting a vulnerability](SECURITY.md)
- [Deployment](docs/DEPLOYMENT.md) · [backup and restore](docs/BACKUP_RESTORE.md)
- [Release and support status](docs/RELEASE_SUPPORT_POLICY.md) · [historical development records](docs/archive/README.md)

## Usage rights

The [Portfolio Evaluation License](LICENSE) permits source review and private local builds solely to assess the author's engineering work. It is not an open-source license and does not grant permission to reuse the project in other software, redistribute it, deploy it for production or use it as a training dataset.

GitHub's public viewing and fork rights remain unchanged. Third-party dependencies keep their own licenses. Contact the [maintainer](https://github.com/ahmetcsekerci) for permission beyond evaluation.
