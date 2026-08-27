# Installation

## Development/demo installation

Requirements are Docker Engine with the Compose plugin and free local ports. The defaults bind only to loopback: web 8080, MQTT 1883/9001, OPC UA 50000 and Modbus TCP 5020.

```bash
docker compose up -d --build --wait
docker compose ps
curl --fail http://127.0.0.1:8080/health/live
curl --fail http://127.0.0.1:8080/health/ready
```

Open `http://127.0.0.1:8080`. For a known development login, set `JWT_USERNAME`, `JWT_PASSWORD` and a 32-or-more-character `JWT_SECRET` before the first start. If no development password is supplied, the gateway creates a random one-time bootstrap password and writes it to the gateway log; production never permits that fallback.

To avoid colliding with another checkout or running stack, give the project and published ports unique values:

```bash
COMPOSE_PROJECT_NAME=edgegateway-demo-2 \
EDGE_PUBLIC_PORT=18080 MQTT_PUBLIC_PORT=11883 MQTT_WS_PUBLIC_PORT=19001 \
OPCUA_PUBLIC_PORT=15000 MODBUS_PUBLIC_PORT=15020 \
docker compose up -d --build --wait
```

Stop without deleting state with `docker compose down`. Delete volumes only for an explicitly disposable project with `docker compose down -v`; that permanently removes its database, backup and broker volumes.

## Production installation

Read [DEPLOYMENT.md](DEPLOYMENT.md), [SECURITY_HARDENING.md](SECURITY_HARDENING.md), [BACKUP_RESTORE.md](BACKUP_RESTORE.md) and the [FAT/SAT checklist](operations/fat-sat-commissioning-checklist.md) before connecting to an OT network.

The production overlay intentionally fails Compose interpolation unless the bootstrap credentials and real site protocol endpoints are supplied. It excludes the demo broker and simulator and starts standalone by default:

```bash
docker compose -f docker-compose.yml -f docker-compose.production.yml \
  up -d --build --wait
```

This command publishes no host port. Select one documented ingress mode in [DEPLOYMENT.md]. Do not use the development override or demo profile for a field installation.

## Acceptance checks

After every install or container recreation, verify:

1. `edge-storage-init` exited successfully and the gateway is healthy.
2. `/health/live` returns 200 and `/health/ready` returns 200 through the chosen ingress.
3. `/app/system/diagnostics` reports the expected database path, storage and leadership state.
4. Each commissioned adapter reconnects and its successful-read counter advances.
5. A known work order or configuration value survives a gateway restart.
6. A verified backup can be created and exported off the edge computer.
