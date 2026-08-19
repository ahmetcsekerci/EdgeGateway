# RC1 failure/recovery qualification trigger

Targeted recovery-only rerun. The already-green static and Docker lifecycle gates are intentionally skipped. This run qualifies simulator restart recovery, MQTT broker restart recovery, abrupt gateway SIGKILL, explicit supervisor/container restart, telemetry recovery, SQLite integrity and durable unclean-shutdown evidence.
