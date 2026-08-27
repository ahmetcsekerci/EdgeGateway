# Upgrade and Rollback

The authoritative procedure is the [field upgrade and rollback runbook](operations/upgrade-rollback-runbook.md).

Before an upgrade, create and export a verified recovery point, record the current image/release identity and retain the previous approved image. The gateway persists release/schema identity and blocks incompatible startup; do not bypass that gate or force an older binary onto a newer database.

Only use a rolling HA upgrade when release notes explicitly declare mixed-version compatibility and the site has commissioned active/passive behavior. Otherwise use a controlled outage. Rollback may require both the previous image and the compatible pre-upgrade database.
