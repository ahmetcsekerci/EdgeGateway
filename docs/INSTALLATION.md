# Installation

## Docker demo

Use Docker Engine with the Compose plugin. Compose 2.32 or newer is the documented baseline for the supplied overlays.

From a fresh clone:

```bash
cp .env.example .env
docker compose up -d --build --wait
docker compose ps
curl --fail http://127.0.0.1:8080/health/live
curl --fail http://127.0.0.1:8080/health/ready
```

Open `http://127.0.0.1:8080`. The development override enables the public `demo-admin` account with password `EdgeGatewayDemo!2026`.

The stack publishes only loopback ports: web 8080, MQTT 1883/9001, OPC UA 50000 and Modbus 5020. Keep these demo services separate from a real plant network.

An AI key is optional. If you add one to `.env`, keep it out of commits and shared logs. Public demo users can invoke enabled provider-backed features, so use a provider budget and appropriate egress restrictions.

### Private development login

For a private environment, set `DEMO_ENABLED=false` and supply `JWT_USERNAME`, a 12–128 character `JWT_PASSWORD`, and a random `JWT_SECRET` of at least 32 characters before first startup.

Without supplied development credentials, an empty database gets a random bootstrap password that is printed once in the gateway log. The public demo account is separate from that bootstrap administrator.

Turning off demo access disables the reserved demo account on the next startup. If it is the only active administrator, startup stops until a private administrator has been provisioned. The 48-hour history toggle in Settings is a separate feature.

### Run another stack on different ports

```bash
COMPOSE_PROJECT_NAME=edgegateway-demo-2 \
EDGE_PUBLIC_PORT=18080 MQTT_PUBLIC_PORT=11883 MQTT_WS_PUBLIC_PORT=19001 \
OPCUA_PUBLIC_PORT=15000 MODBUS_PUBLIC_PORT=15020 \
docker compose up -d --build --wait
```

Stop with `docker compose down` to keep data. Use `docker compose down -v` only when you intend to delete that stack's persistent volumes.

## Develop from source

Use the .NET 8 SDK selected by `global.json` and Node.js 22.12 or newer in the Node 22 line. Docker builds use Node 22.

```bash
dotnet restore EdgeGateway.sln
npm --prefix frontend ci
npm --prefix frontend run build
dotnet build EdgeGateway.sln --configuration Release --no-restore
```

The frontend build creates `src/EdgeGateway.Host/wwwroot`. Run it before publishing or serving the full application outside Docker. Generated browser files are not tracked in Git.

For separate backend/UI development, create a writable local data directory and start the backend:

```bash
mkdir -p .local-data
ASPNETCORE_ENVIRONMENT=Development \
ASPNETCORE_URLS=http://localhost:5000 \
EDGE_DATA_PATH="$PWD/.local-data" \
Sqlite__ConnectionString="Data Source=$PWD/.local-data/edgegateway.db" \
DataProtection__KeysPath="$PWD/.local-data/keys" \
Reporting__ReportsDirectory="$PWD/.local-data/reports" \
Purge__DiskPath="$PWD/.local-data" \
dotnet run --project src/EdgeGateway.Host
```

In another terminal, run `npm --prefix frontend run dev` and open the address Vite prints. Its API and SignalR proxies point to port 5000. A source-only run does not start the simulator or MQTT broker; use the Compose demo when you need the full simulated plant.

## Production-oriented evaluation

Read [Deployment](DEPLOYMENT.md), [Security hardening](SECURITY_HARDENING.md), [Backup and restore](BACKUP_RESTORE.md) and [Commissioning](COMMISSIONING.md) before connecting real equipment.

The explicit production overlay requires credentials and real protocol endpoints. It omits the development override and does not publish a host port:

```bash
docker compose -f docker-compose.yml -f docker-compose.production.yml \
  up -d --build --wait
```

Choose an ingress mode from the deployment guide. The overlay supplies stricter settings; it does not certify an installation or establish a production support commitment.
