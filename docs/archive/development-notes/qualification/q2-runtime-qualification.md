# RC1 Q2 — Production runtime qualification

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../../README.md).

Status: **PASS**

Qualification was deliberately split after the first diagnostic run so already-green jobs were not repeatedly consumed.

## Static prerequisite

- Static gate evidence: `latest-static.md`
- Backend and frontend: PASS

## Production Docker lifecycle

Qualified commit: `1b37d7f7007a21433463defc10980b6d28a3777c`

Evidence: `latest-runtime.md`

The Docker integration job passed the complete disposable brownfield lifecycle:

- production image build and boot;
- OPC UA, Modbus TCP and MQTT commissioning;
- gateway restart persistence and reconnect;
- reviewed XLSX engineering import and live telemetry;
- Shadow Migration parity;
- controlled Cutover rollback rehearsal followed by a fresh accepted Cutover rehearsal;
- signed configuration-package trust, tamper rejection, preflight and staging;
- restart-bound coordinated configuration activation with deliberate runtime drift reversion;
- verified rollback artifact after activation;
- verified SQLite backup and Field Readiness snapshot;
- dependency-aware two-step retirement with forged review-token rejection and preserved physical history.

## Failure and recovery

Qualified commit: `72b74cdf6ec1434b9453eae91d2cac1026b69c9b`

Evidence: `latest-failure.md`

The failure/restart job passed:

- plant simulator restart and adapter recovery;
- MQTT broker restart and telemetry recovery;
- abrupt EdgeGateway SIGKILL without graceful shutdown;
- explicit supervisor/container restart;
- post-crash telemetry recovery;
- live SQLite integrity validation;
- durable `previousShutdownUnclean` field evidence;
- no stranded pending recovery or configuration-activation marker.

## Interpretation

Q2 proves the automated production-runtime and crash-recovery contract on the CI Docker environment. It does **not** replace target-hardware soak, real network impairment qualification, FAT/SAT, or a field pilot.
