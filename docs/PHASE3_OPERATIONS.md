# Phase 3 Operations Guide

## Reporting

The reporting API is available under `/api/reports` and requires the supervisor
role or higher. It supports daily production summaries, shift performance, and
OEE/downtime reports in PDF and Excel formats. Schedules use standard five-field
cron expressions plus an IANA or Windows time-zone identifier. Generated files
are written atomically and every run is recorded in `report_generation_logs`.

Important settings:

| Setting | Default | Purpose |
|---|---:|---|
| `Reporting:ReportsDirectory` | `/data/reports` | Artifact storage root |
| `Reporting:SchedulerPollSeconds` | `15` | Due-schedule polling interval |
| `Reporting:ClaimLeaseMinutes` | `30` | Crash-safe schedule claim timeout |
| `Reporting:MaxConcurrentGenerations` | `2` | PDF/Excel concurrency limit |
| `Reporting:QuestPdfLicense` | `Community` | QuestPDF license selection |

Choose `Professional` or `Enterprise` when the deployment does not qualify for
QuestPDF's Community license. Email delivery uses the SMTP configuration already
managed in Settings. A report remains downloadable when SMTP delivery fails, and
the delivery error is retained in the generation log.

Production, good, and defective headline totals come from the same OEE snapshot
used by the dashboard. Hourly series reuse the configured OEE tag aliases,
good-quality filtering, UTC ordering, and counter reset/jitter rules. The other
sensor and alarm queries execute in one SQLite read transaction so a report does
not mix database versions while ingestion continues.

## OEE

`/api/oee/dashboard` calculates the ISO 22400-style relationship:

`OEE = Availability × Performance × Quality`

- Availability = actual run time / evaluated planned-production time.
- Performance = ideal cycle time × total count / actual run time.
- Quality = good count / total count.

Only `Quality.Good` telemetry is used. State samples are integrated on the time
axis and expire after `Oee:StateStaleAfterSeconds`. Production counters tolerate
small negative jitter and recognize configured reset drops. Downtime Pareto time
is intersected with measured machine-down intervals and each interval is assigned
only once, preventing overlapping alarms from inflating total downtime.

Expired or missing machine-state telemetry is not treated as downtime. It is
reported through `unknownStateMinutes`, `dataCoveragePercent`, and `dataWarnings`,
and excluded from the Availability denominator and Pareto. Operators should treat
low coverage as an incomplete result even when the calculated percentage is high.

Map site tag identifiers with the `Oee:*TagIds` arrays in `appsettings.json` or
equivalent environment variables. Set `Oee:SiteTimeZone` to the plant's IANA or
Windows time-zone identifier, then define recurring `Oee:Shifts`. Each shift has
its local start, duration, applicable days, optional planned-production windows,
and planned breaks expressed as offsets from shift start. Cross-midnight shifts
and daylight-saving transitions are resolved into UTC boundaries. When no shifts
are configured, the engine deliberately falls back to treating the requested
range as planned production for backward compatibility.

The dashboard comparison uses actual named shift occurrences from this calendar.
Runtime, unknown telemetry, counter deltas, downtime, and Pareto attribution are
all clipped to planned-production intervals; meal breaks and other planned stops
therefore do not reduce Availability.

## Metrics and diagnostics

Prometheus scrapes `/metrics`. Gateway-specific series include:

- `edge_gateway_tag_ingestion_total` and `edge_gateway_tag_ingestion_rate`
- `edge_gateway_active_alarms`
- `edge_gateway_adapter_healthy` and `edge_gateway_adapter_reads_total`
- `edge_gateway_channel_depth` and `edge_gateway_channel_capacity`
- `edge_gateway_signalr_clients`
- `edge_gateway_database_file_bytes`
- `edge_gateway_process_cpu_usage_percent`, working-set, and managed-memory gauges
- `edge_gateway_ha_is_leader`
- `edge_gateway_diagnostics_database_query_healthy` and query-age gauges

The supervisor-only `/api/diagnostics` endpoint backs
`/app/settings/diagnostics` with queue, database, process, SignalR, adapter, and HA
state. The public Prometheus endpoint should be restricted to the monitoring
network at the reverse proxy or firewall.

## Active/passive HA

The gateway uses a short-lived, epoch-numbered lease in a shared coordination
database. The active instance renews the lease independently of replication. It
creates online SQLite snapshots (including committed WAL state), hashes each
database/configuration artifact with SHA-256, and atomically publishes a manifest.
The passive verifies and applies new generations. Protocol adapters, ingestion,
alarm evaluation/escalation, purge/sync, and scheduled/manual report side effects
are all fenced by the current lease.

Before an alarm email side effect, the active member validates its lease/epoch and
publishes a fresh replica under the same replication gate. If fencing or replica
publication fails, the notification is not sent. This prevents the promoted node
from replaying stale alarm-notification state; SMTP remains at-most-once because
plain SMTP does not provide a transactional exactly-once acknowledgement.

Compose runs a one-shot `edge-storage-init` service before either gateway so the
non-root runtime UID can use existing `/data`, `/ha`, and `/reports` named volumes.
ASP.NET data-protection keys are persisted in `/ha/dataprotection` for continuity
across recreation and failover.

Start the included two-instance topology with:

```bash
docker compose --profile ha up -d --build
```

The stable UI/API entry point is always `http://localhost:8080`, served by HAProxy.
It polls each member's leader-aware `/health/ready` endpoint and sends traffic only
to the elected member. Port 8081 is bound to `127.0.0.1` for direct standby
diagnostics and is not an application ingress. Confirm the role through
`/api/ha/status`, `/api/diagnostics`, or `edge_gateway_ha_is_leader` rather than
assuming the first container always won election. Default timings use a 10-second
lease and a five-second replication interval. The verified hard-kill test restored
the unchanged port-8080 endpoint in 12 seconds.

The Compose topology uses Docker named volumes and is designed for two processes
on one Docker host. For separate physical hosts, both instances need independent
data disks plus shared storage that guarantees cross-host advisory locks, atomic
rename, durable flushes, and consistent clocks. Do not place the coordinator on
an unvalidated NFS/SMB share. Production multi-host deployments should validate
lease fencing and storage semantics under network partition before commissioning.
Synchronize host clocks and alert on clock drift; the SQLite coordinator uses UTC
lease timestamps and is not a substitute for a server-side distributed TTL system.

## Security hardening

No API credentials belong in `appsettings*.json`. Supply optional AI keys through
`DEEPSEEK_API_KEY`, and provide production JWT credentials through `JWT_SECRET`,
`JWT_USERNAME`, and `JWT_PASSWORD`. Production startup requires explicit strong
credentials. A blank development configuration instead generates one persistent
64-byte JWT key under the shared data-protection directory (mode `0600`) and a
random bootstrap administrator password that is logged once on a fresh database.

SignalR requires an authenticated Viewer-or-higher token, login has an independent
configurable rate-limit bucket, and alarm shelving/suppression identities always
come from the verified JWT. `.env*` and local Cloudflare credentials are excluded
from Docker build contexts. Restrict `/metrics` to the monitoring network and
protect the shared HA/report volumes with host-level access controls and backups.

## Verification

```bash
dotnet build EdgeGateway.sln
dotnet test EdgeGateway.sln
dotnet list EdgeGateway.sln package --vulnerable --include-transitive
npm --prefix frontend run build
docker compose config --quiet
docker compose -f docker-compose.yml build edge-gateway
docker compose --profile ha up -d --build
```

The production Dockerfile uses a framework-dependent ASP.NET runtime because the
current QuestPDF release does not yet support .NET Native AOT. The container still
runs as the non-root .NET `app` user.
