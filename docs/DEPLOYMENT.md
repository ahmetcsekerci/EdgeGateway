# Deployment architecture

The data plane (adapters, ingestion, historian, alarms) is isolated from the control plane (identity, configuration, authorization, deployment) and intelligence plane (OEE, reports, analytics, AI). Optional intelligence failures must not stop ingestion. A reverse proxy provides TLS; the host persists SQLite, logs, keys, certificates and backups.

Single-node is the default reference. HA requires shared keys, explicit leader fencing, tested failover, clock synchronization and operator drain procedures. It is not a distributed database or multi-region consensus system. Central fleet consumers may read heartbeat/inventory documents but cannot perform device writes.
