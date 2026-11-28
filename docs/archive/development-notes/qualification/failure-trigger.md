# RC1 failure/recovery qualification trigger

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../../README.md).

Targeted recovery-only rerun. The already-green static and Docker lifecycle gates are intentionally skipped. This run qualifies simulator restart recovery, MQTT broker restart recovery, abrupt gateway SIGKILL, explicit supervisor/container restart, telemetry recovery, SQLite integrity and durable unclean-shutdown evidence.
