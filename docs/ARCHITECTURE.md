# Runtime Architecture

EdgeGateway is a .NET 8 modular monolith that serves the React operator UI, REST/SignalR management plane, industrial protocol adapters, local historian, alarms, maintenance, reporting and recovery workflows from one process.

## Deployment map

| Component | Purpose | State | Default exposure |
|---|---|---|---|
| `edge-gateway` | Primary application process | `/data`, `/ha`, `/reports` | Internal TCP 8080 |
| `edge-ha-router` | HAProxy ingress; routes only to a ready elected leader | None | Development: `127.0.0.1:8080` |
| `edge-storage-init` | One-shot ownership repair for named volumes | None | None |
| `mosquitto` | Development MQTT broker | Three named volumes | Development loopback 1883/9001 |
| `plant-simulator` | Development OPC UA, Modbus TCP and MQTT plant simulator | None | Development loopback 50000/5020 |
| `edge-gateway-passive` | Optional active/passive peer (`ha` profile) | Separate `/data`; shared `/ha` and `/reports` | Internal; optional loopback 8081 in development |
| `cloudflared` | Optional tunnel connector (`tunnel` profile) | Bind-mounted operator configuration | No host listener |

The browser talks only to HAProxy. HAProxy checks `/health/ready` and sends traffic to the member that reports both healthy storage/database state and elected leadership. `/health/live` is a process-only liveness probe.

## Persistent state

- `edge-data`: SQLite database, runtime configuration, certificates, logs, backups, release identity and recovery markers under `/data`.
- `edge-data-passive`: the passive member's independent `/data` tree.
- `edge-ha`: leadership coordination, replica snapshots and ASP.NET data-protection keys.
- `edge-reports`: report artifacts shared by HA members.
- `mosquitto-config`, `mosquitto-data`, `mosquitto-log`: development broker state.

The SQLite database is owned by the gateway. Do not copy its live database/WAL files as a backup; use the verified backup workflow in [BACKUP_RESTORE.md](BACKUP_RESTORE.md).

## Availability boundary

The code contains lease fencing, readiness routing and replication foundations, but the current product claim is standalone Level 0 only. Treat the `ha` profile as uncommissioned until site-specific split-brain, failover, failback, restored-replica and RTO/RPO tests have passed.
