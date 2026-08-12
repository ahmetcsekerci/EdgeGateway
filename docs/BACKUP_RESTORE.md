# Backup and restore

Backups must contain a manifest with product/schema versions, gateway identity, configuration snapshot, file lengths and SHA-256 checksums. Validate the manifest before copying off-node and again before restore. Stop/drain writes, retain the current data directory, restore into a staging path, verify checksums and SQLite integrity, then atomically activate and run health/adapter checks.

A file copy without successful validation is not a backup. Regular restore drills are required. Encryption and off-site retention are deployment responsibilities. Restore does not make a newer SQLite schema safely readable by older software.
