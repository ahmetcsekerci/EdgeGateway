# EdgeGateway Field Upgrade & Rollback Runbook

This runbook is for a planned software upgrade on an installed gateway. Treat database restore and product downgrade as controlled maintenance operations, not ordinary UI actions.

## Preconditions

1. Record current binary/version, Git/release identifier and `/data/release-state.json`.
2. Confirm current CI/release evidence and SBOM are archived.
3. Confirm `/app/system/diagnostics` is healthy before changing anything.
4. Confirm protocol adapters are healthy and note current read/error counters.
5. Confirm sufficient free storage for at least two full database copies plus WAL growth.
6. Open an approved maintenance window. For a multi-member HA site, prevent uncontrolled operator/configuration changes for the duration of the upgrade/restore.

## Mandatory pre-upgrade recovery point

1. At `/app/system/gateway`, create a database backup.
2. Verify the `.db.metadata.json` sidecar exists.
3. Verify SHA-256/release identity by using the product restore validation path or commissioning tooling.
4. Copy/archive the backup according to the site's backup policy when loss of the edge computer is in scope.
5. Record the backup filename in the change ticket.

The runtime also creates a verified `edgegateway_pre_upgrade_*` safety backup when it detects a compatible persisted release transition. This automatic copy is a second safety layer, not a replacement for the operator's explicit pre-change recovery point.

## Standalone upgrade

1. Create/verify the pre-upgrade backup.
2. Deploy the new image/package and restart the gateway using the site's normal deployment mechanism.
3. Do not delete the previous image/package until acceptance is complete.
4. Verify startup completes and `release-state.json` records the expected product/schema generation.
5. Verify `/app/system/diagnostics`: database, storage, runtime and leadership state.
6. Verify `/app/engineering/connectivity`: all commissioned adapters recover and read counters advance.
7. Verify one process screen, one trend/history query, alarms and a representative work-order/report workflow.
8. Observe for the site's stabilization period before closing the change.

## HA upgrade

Use a rolling procedure only when the release notes explicitly state that old/new members are cross-version compatible for the transition.

1. Create/verify the cluster's pre-upgrade recovery point from the active member.
2. Record active/passive instance IDs, epoch and latest successful replication time.
3. Upgrade the passive member first.
4. Verify the upgraded passive can read coordination/replication state and remains non-serving while the old leader is healthy.
5. Perform a controlled failover and verify the upgraded member becomes the healthy leader within the agreed RTO.
6. Verify protocol acquisition, historian, alarms and operator endpoint on the new leader.
7. Upgrade the former leader.
8. Verify both members converge on the same leadership/replication state.
9. Run the HA failure/failback SAT subset before closing the maintenance window.

If a release changes persisted schema in a way that is not backward-compatible, use a coordinated outage instead of a mixed-version rolling deployment.

## Startup compatibility protection

EdgeGateway persists product/schema identity next to the database. Startup is blocked when the binary is not allowed to run against the recorded persisted generation. Do not bypass this check casually. `Deployment:AllowExplicitDowngrade` is an emergency/controlled mechanism and must be accompanied by a compatible restored database or an explicit migration plan.

## Rollback: application-only

Use this only when the previous binary is compatible with the current persisted schema.

1. Stop the affected gateway member(s).
2. Redeploy the previous approved image/package.
3. Start the gateway.
4. Verify the release compatibility gate permits startup.
5. Execute the same diagnostics/connectivity/process/alarm checks used after an upgrade.

If startup is blocked because the database/schema is newer than the old binary supports, **do not force the old binary onto the newer database**. Use database rollback below.

## Rollback: database restore

1. Select the verified backup created before the unwanted data/schema/configuration change.
2. From `/app/system/gateway`, invoke Restore and confirm the selected filename carefully.
3. The gateway queues a hash-pinned restore, creates an `edgegateway_pre_restore_*` rollback copy of the current database, exits and restarts.
4. During startup the selected backup is validated again before replacement.
5. With HA enabled, the restored database is published as the authoritative HA replica before the normal leadership service starts so a stale pre-restore replica cannot silently reapply newer state.
6. Wait for `/app/system/diagnostics` to return to the expected Ready/leader state.
7. Verify semantic rollback using a known post-backup marker (for example a test work order created after the backup should be absent).
8. Verify all protocol adapters recover and counters advance.
9. Verify `/data/release-state.json` matches the restored release/schema identity.
10. Keep the automatically created `edgegateway_pre_restore_*` copy until the rollback is formally accepted.

### Important HA limitation / maintenance rule

A cluster-wide restore is an administrative state replacement. During the restore window, do not allow another member/operator to create newer business state intentionally. If the site has an independently running passive member, perform the restore inside a controlled maintenance window and verify the authoritative restored replica on both sides before reopening operator writes.

## Restore verification evidence

Capture at minimum:

- selected backup filename and SHA-256 metadata;
- `edgegateway_pre_restore_*` filename;
- restore time/change ticket;
- post-restart `release-state.json`;
- `/app/system/diagnostics` HA/database screenshot or exported evidence;
- `/app/engineering/connectivity` adapter health;
- semantic probe proving post-backup state was removed;
- final operator acceptance.

## Abort conditions

Stop the upgrade/rollback and escalate if any of the following occur:

- backup integrity/SQLite validation fails;
- release compatibility check blocks startup;
- HA does not converge to one leader;
- restored semantic state is replaced by newer data unexpectedly;
- protocol adapters do not recover within the agreed window;
- unexplained database/WAL growth or disk-pressure alarms appear;
- HIGH/CRITICAL release security gate failed without an approved exception.

Do not solve an abort condition by deleting release/restore metadata or forcing an incompatible binary to start. Preserve evidence and use the last verified recovery point.
