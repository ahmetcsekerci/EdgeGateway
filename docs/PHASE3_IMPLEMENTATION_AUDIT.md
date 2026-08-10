# Enterprise Roadmap Implementation Audit

Audit date: 2026-08-10

## Phase 1 and Phase 2 verification

The repository audit does **not** support the premise that Phases 1 and 2 are
fully complete. Existing functionality was preserved, but these earlier-roadmap
gaps remain outside the requested Phase 3 implementation scope.

| Roadmap area | Verified state |
|---|---|
| Authenticated tag writes and trusted audit identity | Implemented; write/select operations are JWT- and role-gated and identity comes from the validated token. |
| Tamper-evident audit chain | Missing; write/audit records are not linked by a persisted cryptographic hash chain. |
| Store-and-forward cloud synchronization | Incomplete; the configured synchronization target remains a no-op implementation. |
| Alarm shelving | Partial; shelving exists, but the complete roadmap workflow and verification coverage are not present. |
| Retention and purge | Partial; age/disk-pressure deletion exists, but export-before-purge is not implemented. |
| Per-tag `WriteRoles` authorization | Missing. |
| Phase 1 protocol integration harness | Missing. |
| Sparkplug B payload compliance | Incomplete; the adapter still emits JSON rather than Sparkplug B protobuf payloads. |
| OPC UA Alarms & Conditions | Missing. |
| SCADA widget library | Partial; zoom/pan exists, while the requested enterprise widget breadth is not complete. |
| Alarm flood suppression and dynamic thresholds | Missing. |

## Phase 3 implementation

| Work package | Implemented result |
|---|---|
| Scheduled reports | Cron/time-zone schedules, durable SQLite claims/logs, QuestPDF and ClosedXML artifacts, SMTP attachments, manual downloads, and `/app/reports`. Report totals reuse the OEE signal mappings/counter rules and remaining reads share one SQLite snapshot. |
| OEE | A × P × Q calculator, good-quality/UTC signal handling, counter jitter/reset logic, timezone/DST-aware production calendars, planned-break exclusion, explicit telemetry coverage, non-overlapping downtime attribution, named shift comparisons, and `/app/oee`. |
| Observability | Prometheus `/metrics`, cached/staleness-aware database counts, queue/alarm/adapter/process/SignalR/HA metrics, supervisor diagnostics API, and `/app/settings/diagnostics`. |
| Active/passive HA | Epoch-fenced short leases, boot-unique owner tokens, independent renewal/replication loops, verified SQLite/config snapshots, passive API/worker fencing, a leader-aware HAProxy entry point, pre-notification replication fencing, and a Compose standby profile. |
| Commercial hardening | Current secure OPC Foundation package line, generated development-only bootstrap credentials, persistent data-protection keys, authenticated SignalR, login throttling, secure audit identities, non-root writable-volume initialization, credential/build-context hardening, and reporting/OEE/failover tests. |

## Verification evidence

- `dotnet build EdgeGateway.sln --no-restore`: zero errors.
- `dotnet test EdgeGateway.sln --no-build --no-restore`: 137 passed, 0 failed.
- `npm run build` and `npm run lint`: successful (pre-existing lint warnings remain).
- Production Docker image and normal/HA/production Compose configurations build successfully.
- `dotnet list EdgeGateway.sln package --vulnerable --include-transitive`: no vulnerable packages reported.
- Live PDF and XLSX generation returned valid `%PDF` and ZIP/XLSX signatures.
- Passive writes returned HTTP 409 and passive readiness returned HTTP 503.
- A hard-killed active instance failed over through the unchanged port-8080 HA
  endpoint in 12 seconds (below the 15-second acceptance bound), advanced the
  fencing epoch, and restarted active-only protocol/alarm/report processing.
- After failover, OPC UA, Modbus TCP, and MQTT all reported healthy on the promoted
  member; restarting the old active left it fenced as passive.

## Deployment boundary

The included HA profile is verified for two containers on one Docker host. It
replicates consistent online SQLite snapshots at a configured interval rather
than providing synchronous multi-node database consensus, so writes committed
after the last successful snapshot remain inside the documented RPO. A multi-host
deployment needs a coordinator/storage design with proven partition, locking,
clock, atomic-rename, and durability semantics before it can be called production
HA. SMTP credentials, site OEE tag mappings/calendar, production JWT secrets, and
the applicable QuestPDF license must be supplied by the operator.
