# Upgrade and rollback

Before upgrade: verify a recent restorable backup, free space, target software/schema compatibility, configuration signature/target, certificate expiry and HA role. Drain an HA leader before replacement. Run package dry-run/preflight and stage configuration before activation.

Application rollback is permitted only when the previous version declares the current schema readable. If migration crossed that boundary, restore the validated pre-upgrade backup instead; this loses post-backup writes and must be an explicit operational decision. Never advertise arbitrary in-place SQLite downgrade.
