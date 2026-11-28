# Architecture

EdgeGateway is a modular monolith: one ASP.NET Core process hosts the API, background workers and application services. React provides the browser UI, and SQLite holds local state.

## Data flow

1. Protocol adapters read values from OPC UA, Modbus, MQTT or Sparkplug B sources.
2. A bounded ingestion channel passes measurements to the ingestion worker.
3. Processing applies timestamp/quality handling, deadband filtering, calculated tags and alarms.
4. SQLite stores history and application records.
5. REST endpoints handle queries and authorized changes. SignalR delivers live updates to the UI.
6. Optional data routes and store-and-forward workers deliver selected data upstream.

The optional AI provider supports advice and layout generation. It is outside the device-control authority path.

## Code boundaries

| Project | Responsibility |
| --- | --- |
| `EdgeGateway.Core` | Domain types, contracts and rules |
| `EdgeGateway.Host` | HTTP API, adapters, orchestration, reporting and background services |
| `EdgeGateway.Infrastructure.Sqlite` | Repositories, migrations and database access |
| `EdgeGateway.Infrastructure.Retention` | Retention and cleanup policies |
| `frontend` | React screens, typed API clients and browser tests |

The Vite build writes the browser application to `src/EdgeGateway.Host/wwwroot`. Docker builds the UI from source and copies it into the runtime image.

## Container topology

| Service | Role | Published by the development override |
| --- | --- | --- |
| `edge-gateway` | Application and background workers | No direct host port |
| `edge-ha-router` | HAProxy entry point and readiness routing | Loopback TCP 8080 |
| `edge-storage-init` | One-time named-volume ownership setup | None |
| `plant-simulator` | Simulated OPC UA, Modbus and MQTT plant | Loopback TCP 50000 and 5020 |
| `mosquitto` | Development MQTT broker | Loopback TCP 1883 and 9001 |
| `edge-gateway-passive` | Optional passive peer, `ha` profile | Loopback TCP 8081 when enabled |
| `cloudflared` | Optional tunnel connector, `tunnel` profile | None |

HAProxy sends requests to a member whose `/health/ready` endpoint reports that it is ready to serve. `/health/live` checks process liveness. The same ingress is used for a standalone instance.

## Persistent state

| Volume | Contents |
| --- | --- |
| `edge-data` | Primary database, runtime settings, logs, certificates, backups and recovery markers |
| `edge-data-passive` | Passive member's separate data directory |
| `edge-ha` | Coordination state, replication snapshots and data-protection keys |
| `edge-reports` | Generated reports |
| `mosquitto-*` | Development broker configuration, data and logs |

Use the [backup workflow](BACKUP_RESTORE.md) for a consistent database copy. Also protect encryption keys, external certificates and deployment secrets separately.

## Availability limits

Lease fencing, readiness routing and replication are implemented. Independent failure domains, real device recovery and HA recovery-time/data-loss targets are not established by this repository. Treat the `ha` profile as an evaluation feature until the intended topology passes site-specific tests.
