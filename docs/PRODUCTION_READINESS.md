# EdgeGateway — Production Readiness Roadmap

Status as of this audit: **the end-to-end pipeline works.** Tag discovery, import,
OPC UA subscription, SignalR streaming, and SQLite persistence were all verified
against the live `opc-plc` simulator. This document records what was fixed, what
is verified, and what remains before an unattended production deployment.

---

## 1. Verified working (measured, not assumed)

Verified by running the gateway against the `mcr.microsoft.com/iotedge/opc-plc`
container on `opc.tcp://localhost:50000`:

| Step | Result |
|---|---|
| `POST /api/tags/discover` (OPC UA) | 500 nodes, 0 errors, ~0.8 s |
| Data type resolution from server | 305/500 resolved to real types |
| `POST /api/tags/discover/import` | `{"imported":9,"subscribed":9}` |
| OPC UA subscription | `9/9 items active`, 500 ms publishing interval |
| SignalR `TagValueBatch` | 16 batches / 73 values / 7 tags in 8 s |
| SQLite persistence | 1 522 rows, growing continuously |
| Reconnect after PLC outage | keep-alive fault detected → reconnected on attempt 1 → `9/9` resubscribed |
| REST surface | 14 public endpoints `200`, 3 protected endpoints `401` → `200` with JWT |
| `dotnet build` | 0 errors |
| `tsc -b` + `oxlint` | 0 errors, 0 findings |

---

## 2. Remaining work before production

### 2.1 Blocking — must be done

| # | Item | Why |
|---|---|---|
| B1 | **Set `Jwt__Secret` and `Jwt__Password`** via `.env` / secret manager | The default signing key is in public source; anyone could mint an admin token. The gateway now *refuses to start* under `ASPNETCORE_ENVIRONMENT=Production` if unset — set them or production boot fails by design. |
| B2 | **Upgrade `OPCFoundation.NetStandard.Opc.Ua`** | Restore resolves 1.5.372.113 (the pinned 1.4.373.26 does not exist on nuget.org), which carries `GHSA-qm9f-c3v9-wphv` (high) and `GHSA-7vfh-cqpc-4267` (moderate). Pin an explicit patched version. |
| B3 | **Set `OpcUa__AcceptUntrustedCertificates=false`** and trust the real server cert | Currently `true` so the self-signed simulator works. Left `true` in production, any host that answers on the endpoint is trusted (MITM). Place the server cert in `/data/certificates/opcua-primary/trusted`. |
| B4 | **Add a login UI** | `/api/admin/*` (backup/restore) and `/api/private/*` are JWT-protected and the SPA has no sign-in screen, so the Settings page's backup features return 401. Either add a login modal or move backups behind a different trust boundary. |

### 2.2 High priority

- **Automated tests.** There are currently none. Highest-value first:
  - `AdapterTypeKey.Normalize` and `AdapterTagSynchronizer.Matches` (pure, trivial to test, and they gate whether telemetry flows at all).
  - `SqliteTagRepository` round-trip against an in-memory SQLite DB — this audit found the repository silently dropping six columns; a round-trip test would have caught it immediately.
  - `SqliteMigrator` upgrade path (old schema → `ALTER TABLE` → all columns present).
  - `IngestionWorker` time-based flush (the bug where data never reached disk with few tags).
  - An integration test against `opc-plc` in CI via testcontainers.
- **TLS.** The gateway serves plain HTTP on 8080. Terminate TLS at Cloudflare Tunnel (already scaffolded) or configure Kestrel with a certificate. Do not expose 8080 directly.
- **Rate limiting review.** `RateLimitingMiddleware` is registered but its limits were not tuned or load-tested.
- **Alarm rules have no UI.** `getAlarmRules` / `createAlarmRule` / `deleteAlarmRule` exist in the API client but no page calls them; rules can only be created via raw API.

### 2.3 Medium priority

- **Discovery node cap.** OPC UA browse stops at 500 nodes. The `Server` diagnostics subtree is now skipped so the budget goes to real process tags, but large address spaces still truncate. Add paging or a user-supplied root node.
- **Bundle size.** The SPA is a single 796 kB chunk (249 kB gzipped). Route-level `React.lazy` would cut first paint substantially on constrained devices.
- **`GET /api/tags` returns all rows.** Fine for hundreds of tags; add server-side paging before thousands.
- **Structured metrics.** `prometheus-net` is wired and `/metrics` is protected, but no gateway-specific counters (ingest rate, adapter health, dropped values) are exported yet.
- **`DataSyncWorker` targets `NoOpSyncTarget`.** Cloud/NAS sync is scaffolding only.
- **Two unused frontend dependencies.** `recharts` and `@tanstack/react-query` are
  declared in `package.json` but imported nowhere (verified against `HEAD` too).
  `recharts` is what dragged in the `react-is` peer that broke `npm ci` inside
  Docker — `react-is` is now pinned explicitly so the build is deterministic, but
  dropping both dependencies would remove the problem at its source:
  ```bash
  npm --prefix frontend uninstall recharts @tanstack/react-query react-is
  ```
  Left in place because removing declared dependencies is your call.
- **844 build artifacts are committed to git** (`src/**/bin`, `src/**/obj`). A root
  `.gitignore` now prevents new ones, but the existing files need untracking —
  this rewrites a lot of index state, so it is left as an explicit decision:
  ```bash
  git rm -r --cached 'src/**/bin' 'src/**/obj'
  ```
  Until then every build dirties the working tree and pollutes diffs.

### 2.4 Raspberry Pi / ARM deployment notes

- Both Dockerfiles now derive the runtime ID from BuildKit's `TARGETARCH`, so
  `docker buildx build --platform linux/arm64` and `linux/amd64` both work.
  Previously `linux-arm64` was hardcoded and x86 hosts could not build the image.
- The production image uses `runtime-deps:8.0-noble-chiseled` (multi-arch,
  non-root UID 1654). It has **no shell**, so `HEALTHCHECK CMD` cannot run inside it —
  probe `GET /health` and `GET /ready` from outside, or use Kubernetes `httpGet` probes.
- Native AOT cross-compilation from an x86 host to arm64 is not supported by the
  .NET SDK. Build ARM images **on** an ARM host (Apple Silicon, Pi 5, ARM CI runner),
  or use `Dockerfile.dev` (`PublishAot=false`), which cross-compiles fine.
- Persist `edge-data:/data` on reliable storage. SD cards wear out under WAL-mode
  SQLite writes; prefer an SSD/USB3 drive and keep `Purge__MaxAgeDays` conservative.
- Set `EDGE_DATA_PATH` if `/data` is not the mount point. All paths (logs,
  certificates, backups, `config.json`) now derive from it.

---

## 3. Configuration reference

| Variable | Default | Notes |
|---|---|---|
| `EDGE_DATA_PATH` | `/data` | Root for logs, certificates, backups, `config.json`. |
| `EDGE_CONFIG_PATH` | `$EDGE_DATA_PATH/config.json` | Runtime config file. |
| `Sqlite__ConnectionString` | `Data Source=edgegateway.db` | |
| `OpcUa__DefaultEndpoint` | `opc.tcp://opc-plc:50000` | |
| `OpcUa__PublishingIntervalMs` | `500` | |
| `OpcUa__UseSecurity` | `false` | `true` prefers `Basic256Sha256` over `None`. |
| `OpcUa__AcceptUntrustedCertificates` | `true` outside Production | **Set `false` in production.** |
| `MQTT__Host` / `MQTT__Port` / `MQTT__Topic` | `mosquitto` / `1883` / `sensors/#` | Env now overrides `config.json`. |
| `Purge__CheckInterval` | `00:10:00` | |
| `Purge__MaxAgeDays` | `30` | |
| `Jwt__Secret` | *(none)* | **Required in Production.** `openssl rand -base64 48` |
| `Jwt__Username` / `Jwt__Password` | `admin` / *(none)* | **Password required in Production.** |

---

## 4. Operational runbook

```bash
# Bring up the stack (dev image with healthcheck)
docker compose up -d --build

# Production image (chiseled, Native AOT, non-root) — build on a host
# matching the target architecture
ASPNETCORE_ENVIRONMENT=Production \
JWT_SECRET="$(openssl rand -base64 48)" \
JWT_PASSWORD='<strong-password>' \
docker compose -f docker-compose.yml up -d --build

# Health / readiness
curl -f http://localhost:8080/health
curl -f http://localhost:8080/ready

# Discover and import OPC UA tags from the CLI
curl -X POST http://localhost:8080/api/tags/discover \
  -H 'Content-Type: application/json' \
  -d '{"adapterType":"opcua","connectionString":"opc-plc:50000"}'

# Live pipeline status (adapter health, ingest rate, subscribed tag counts)
curl -s http://localhost:8080/api/monitoring/status

# Authenticated backup
TOKEN=$(curl -s -X POST http://localhost:8080/api/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"username":"admin","password":"<password>"}' | jq -r .token)
curl -X POST -H "Authorization: Bearer $TOKEN" http://localhost:8080/api/admin/backup
```

Backups are written to `$EDGE_DATA_PATH/backups` (on the persisted volume).
