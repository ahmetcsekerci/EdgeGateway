# Endurance and fault qualification

This gate produces repeatable evidence for long-running telemetry/historian continuity and bounded recovery. It does not convert a laptop run into target-hardware evidence: record the target model, storage medium, operating system, network topology, and exact release digest alongside the generated evidence directory.

## Safety boundary

The fault runner refuses to execute unless `COMPOSE_PROJECT_NAME` explicitly selects the intended stack and `ENDURANCE_FAULT_INJECTION=I_UNDERSTAND` is present. Do not point it at a customer or development stack containing irreplaceable data. Disk pressure is a bounded temporary file, limited to 1–1024 MiB and removed on exit.

Preview the schedule without changing any runtime state:

```bash
scripts/qualification/endurance-faults.sh --hours 72 --interval 60 --plan
```

## Execution ladder

Use the same target, image digest, configuration, and realistic tag rates for every stage:

1. Two-hour shakedown.
2. Twenty-four-hour extended run.
3. Seventy-two-hour final run.

Example:

```bash
export COMPOSE_PROJECT_NAME='edgegateway-target-qualification'
export SOAK_BASE_URL='http://127.0.0.1:8080'
export SOAK_USERNAME='<qualification-admin>'
export SOAK_PASSWORD='<password>'
export ENDURANCE_FAULT_INJECTION='I_UNDERSTAND'
export ENDURANCE_DISK_FILL_MIB='256'
export ENDURANCE_MAX_RTO_SECONDS='180'
scripts/qualification/endurance-faults.sh --hours 2 --interval 60
```

The scheduled events are simulator restart, broker restart, abrupt gateway SIGKILL, bounded disk pressure, and complete Compose-stack power-cycle simulation. Each event must recover readiness within the configured RTO. The passive monitor simultaneously verifies sample availability, database query health, telemetry/historian progress, queue pressure, memory/thread bounds, disk utilization, and endpoint latency.

Evidence is written beneath `docs/operations/qualification/local/endurance/<UTC timestamp>/`:

- `samples.ndjson`: raw time-series observations;
- `summary.json`: machine-readable gate result and bounds;
- `events.ndjson`: fault timestamps, results, and observed RTO;
- `monitor.log`: operator-readable monitor output.

Only a successful run of at least 72 hours on the declared target is final endurance evidence. A physical power-removal test, off-device restore drill, and commissioned multi-node HA SAT remain separate because containers cannot faithfully simulate power electronics, storage-controller behavior, or independent hosts.
