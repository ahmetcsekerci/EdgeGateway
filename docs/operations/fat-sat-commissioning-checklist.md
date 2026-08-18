# EdgeGateway FAT / SAT Commissioning Checklist

This checklist is the minimum release gate for an industrial site. Record evidence (screenshot, exported configuration, test result, ticket or log reference) for every checked item. A failed mandatory item blocks handover.

## 1. Build and release identity

- [ ] Exact Git commit / release package recorded.
- [ ] CI is green for backend, frontend, browser stability, protocol integration, recovery engineering and software-supply-chain gates.
- [ ] `release-state.json` is readable and matches the commissioned binary/schema generation.
- [ ] SBOM artifact is archived with the release package.
- [ ] HIGH/CRITICAL dependency/container findings are either zero or covered by an approved, time-bounded exception.

## 2. Production security

- [ ] Production start fails when `JWT_SECRET` is missing/default/short.
- [ ] Production start fails for default/common bootstrap credentials.
- [ ] Production CORS contains only explicitly approved HTTPS origins; no wildcard/loopback origin.
- [ ] OPC UA trust/security configuration matches the plant certificate policy; `AcceptUntrustedCertificates` is not enabled in Production.
- [ ] Development stability-test mode is disabled.
- [ ] TLS termination/certificate validity is verified at the published operator endpoint.
- [ ] Operator, supervisor and admin roles are tested with least-privilege accounts.

## 3. Network and time

- [ ] Site-specific `network-firewall-matrix.md` is completed and approved.
- [ ] No simulator/development protocol port is exposed in Production.
- [ ] DNS resolution works only through approved resolvers where DNS is required.
- [ ] NTP/time synchronization is healthy; system clock/timezone are documented.
- [ ] Gateway, PLC, broker and operator timestamps agree within the site tolerance.

## 4. Storage and database

- [ ] `/data` (or configured data path) is persistent and has expected ownership/permissions.
- [ ] Free disk capacity meets site retention sizing.
- [ ] SQLite diagnostics show the expected main DB path and healthy WAL operation.
- [ ] Retention policy displayed at `/app/system/gateway` matches the commissioned value.
- [ ] Emergency disk purge threshold/behavior is documented for operations.

## 5. Backup, restore and rollback drill

- [ ] Create a backup from `/app/system/gateway`.
- [ ] Backup has sidecar metadata, SHA-256 and a valid release identity.
- [ ] Create a clearly named post-backup work order, e.g. `FAT-RESTORE-PROBE`.
- [ ] Restore the pre-probe backup.
- [ ] Gateway restarts automatically.
- [ ] `FAT-RESTORE-PROBE` is absent after restart (semantic rollback proven).
- [ ] `edgegateway_pre_restore_*.db` and its metadata exist.
- [ ] HA diagnostics return to `Ready` / `Active · leader` or the expected site role.
- [ ] All configured protocol adapters return to Healthy after restore.
- [ ] The restored DB is also the authoritative HA replica; no stale pre-restore state reappears after lease renewal/failover.

## 6. Protocol connectivity and acquisition

For each commissioned adapter/device:

- [ ] Endpoint, protocol, poll interval, device/unit/node identity and tag count are approved.
- [ ] Healthy state is visible at `/app/engineering/connectivity`.
- [ ] Successful read counter increases over at least five polling intervals.
- [ ] Failed reads remain zero during the stable FAT/SAT observation window or have a documented explanation.
- [ ] Disconnect device/broker/server: degraded/offline state appears within the expected detection time.
- [ ] Restore connectivity: adapter automatically recovers without restarting the whole gateway.
- [ ] A protocol failure does not stop acquisition from unrelated adapters.

## 7. Tags and historian

- [ ] Engineering tag list matches the approved I/O/tag schedule.
- [ ] Data type, address/node/topic, scale, unit and write permission are verified for representative tags.
- [ ] Live values match an independent PLC/device reference for representative analog, digital and counter signals.
- [ ] `/app/operations/trends` displays live data.
- [ ] Historical query across a known time window returns expected samples.
- [ ] CSV/Excel export, when in scope, matches displayed values/timestamps.
- [ ] Stale/bad-quality behavior is visibly distinguishable from a valid value.

## 8. Process visualization and control

- [ ] Published process screen opens at `/app/operations/process`.
- [ ] Every displayed tag binding resolves; no unintended stale/missing bindings.
- [ ] Units, decimal precision, engineering ranges and alarm colors are approved by operations.
- [ ] For every write-capable control: role, confirmation/interlock behavior, write result and audit entry are verified against a safe FAT target.
- [ ] No write test is performed on live plant equipment without an approved SAT method statement.

## 9. Alarm management

- [ ] Representative Critical, Warning and Info rules are exercised.
- [ ] Alarm appears with correct source, priority, timestamp and message.
- [ ] Acknowledge requires the expected role and records user/time.
- [ ] Return-to-normal/clear behavior is correct.
- [ ] History retains the event after it leaves Active.
- [ ] Notification path (SMTP or configured mechanism) is tested where in scope.
- [ ] Alarm flood scenario does not make the UI unusable or stop acquisition.

## 10. Maintenance / work orders

- [ ] Create, edit and transition a work order through the allowed lifecycle.
- [ ] Priority/filter/table/Kanban behavior is verified.
- [ ] Work orders survive a normal gateway restart.
- [ ] Backup/restore semantic drill proves work orders follow restored database state.
- [ ] Authorization for creation/approval/closure matches the site role model.

## 11. Analytics and reports

- [ ] OEE source signals are configured; no unexplained `missing signal` warnings remain for a site claiming OEE readiness.
- [ ] Availability, Performance and Quality are checked against a manually calculated reference interval.
- [ ] Downtime classification/workflow is exercised where in scope.
- [ ] On-demand PDF/Excel report generation succeeds.
- [ ] Scheduled report delivery succeeds where configured.
- [ ] AI/advisory features are explicitly marked enabled, disabled or not commissioned; absence of an external AI key must not impair core SCADA/gateway functions.

## 12. HA and failure engineering

Where HA is commissioned:

- [ ] Active and passive instance IDs are unique.
- [ ] Shared coordination/replication storage is available only to gateway members.
- [ ] Passive is not serving writes/operator traffic while a healthy leader exists.
- [ ] Kill active gateway: published endpoint recovers within agreed RTO.
- [ ] Historian/protocol acquisition resumes and data gap is measured.
- [ ] No split-brain evidence; epoch/leader state converges.
- [ ] Failback behavior is documented and tested.
- [ ] Restore drill is repeated with HA enabled so stale replication cannot undo the restore.

## 13. Recovery and supportability

- [ ] Restart gateway only: system recovers.
- [ ] Restart MQTT broker / simulator or representative protocol server: system recovers.
- [ ] Restart Docker host/edge computer: persistent state and services recover.
- [ ] Diagnostics page exposes enough runtime/storage/protocol evidence for first-line troubleshooting.
- [ ] Log rotation and disk growth are checked.
- [ ] Site backup location, retention, recovery owner and escalation path are recorded.
- [ ] `upgrade-rollback-runbook.md` has been reviewed by the commissioning/support owner.

## FAT / SAT sign-off

| Gate | FAT result | SAT result | Evidence / deviation | Owner |
|---|---|---|---|---|
| Security | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| Network/time | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| Storage/backup/restore | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| Protocols/tags/historian | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| Visualization/alarms | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| Maintenance/analytics | ☐ Pass ☐ Fail | ☐ Pass ☐ Fail |  |  |
| HA/recovery | ☐ Pass ☐ N/A ☐ Fail | ☐ Pass ☐ N/A ☐ Fail |  |  |
| Supply chain/SBOM | ☐ Pass ☐ Fail | ☐ Confirmed |  |  |

Any deviation left open at handover must have an owner, risk classification, compensating control and due date.
