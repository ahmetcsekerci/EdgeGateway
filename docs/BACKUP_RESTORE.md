# Backup and Restore

## What is protected

The built-in workflow creates a consistent SQLite backup under `/data/backups` using SQLite `VACUUM INTO`. Every restorable `.db` has a `.db.metadata.json` sidecar containing its filename, size, SHA-256 and product/schema identity. Validation checks all of those fields and runs SQLite `PRAGMA quick_check`.

The database backup does not by itself protect external bind-mounted certificates, independently managed tunnel credentials, site firewall configuration or copies stored only on the same failed host. Include those items in the site's separate configuration-management and disaster-recovery plan.

## Create and export a backup

1. Sign in as an administrator and open `/app/system/gateway`.
2. Create a backup and confirm it is marked verified with a SHA-256 value.
3. Keep the `.db` and matching `.db.metadata.json` together.
4. Copy both artifacts to access-controlled storage outside the edge computer.
5. Record the artifact name/hash, release identity, time, operator and retention decision.

Do not use a filesystem copy of the live `edgegateway.db`, `-wal` and `-shm` files as the primary backup method.

Independently qualify the exported pair on storage outside the gateway:

```bash
python3 scripts/qualification/off-device-restore.py /export/edgegateway_YYYYMMDD_HHMMSS_mmm.db --destination /mounted/off-device-proof
```

The command rechecks SHA-256 after transfer, opens the copy read-only with an independent SQLite runtime, runs `PRAGMA quick_check`, inventories tables/tags, measures verification RTO and writes `off-device-restore-evidence.json`.

## Restore

Restore is deliberately restart-bound and Admin-only:

1. Place the verified `.db` and sidecar in `/data/backups` with runtime-readable ownership.
2. In `/app/system/gateway`, run recovery preflight for the exact filename.
3. Review compatibility, SHA-256 and release/schema identity.
4. Stage the plan with a maintenance reason, then execute the same plan ID.
5. The process exits. `restart: unless-stopped` starts the container again.
6. Before SQLite opens, startup validates the approved hash again, creates an `edgegateway_pre_restore_*` rollback backup, replaces the database and records the restored release identity.
7. Wait for `/health/ready`; verify diagnostics, adapters and a semantic marker created after the selected backup.

Keep the pre-restore rollback artifact until operator acceptance. A failed integrity or compatibility check blocks startup/restore; preserve the marker and logs for investigation instead of deleting evidence.

## HA caution

Restore is a cluster-wide administrative state replacement. Freeze writes during the window and verify the authoritative restored replica before reopening traffic. Do not claim HA recovery readiness until a real two-member restore/failover drill proves stale state cannot reappear.

The detailed field sequence and abort conditions are in the [upgrade/rollback runbook](operations/upgrade-rollback-runbook.md).
