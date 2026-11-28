# EdgeGateway RC1 Qualification Status

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../../README.md).

This document is the source of truth for the `agent/field-release-gate` release-candidate qualification. Feature development is frozen unless a qualification result exposes a release blocker.

## Gate matrix

| Gate | Scope | Current status | Evidence / command |
|---|---|---|---|
| Q1 Static | Release backend build + backend tests + frontend lint/unit/build | **PASS** | `docs/archive/development-notes/qualification/latest-static.md` |
| Q2 Production runtime | Production Docker lifecycle, protocol commissioning, restart persistence, migration/cutover/config/recovery rehearsal | **PASS** | `docs/archive/development-notes/qualification/q2-runtime-qualification.md` |
| Q2 Failure/recovery | Simulator/broker restart, gateway SIGKILL, telemetry recovery, SQLite integrity, unclean-shutdown evidence | **PASS** | `docs/archive/development-notes/qualification/latest-failure.md` |
| Q3 Supply chain | NuGet/npm audit, production image, SBOM, HIGH/CRITICAL image scan | **PENDING LOCAL** | `bash scripts/qualification/rc1-local.sh supply` |
| Q4 Browser UAT | Real host/auth, route inventory, RBAC, mutations, lazy chunks, SignalR, brownfield workflow RBAC | **PENDING LOCAL** | `bash scripts/qualification/rc1-local.sh browser` |
| Q5a STAB-4 performance | Browser/runtime latency, lifecycle ownership, heap/listener/request stability | **PENDING LOCAL** | `bash scripts/qualification/rc1-local.sh performance` |
| Q5b Capacity profile | 5k/20k/50k production tag repository + historian batch writer + authenticated read profile | **PENDING LOCAL** | `bash scripts/qualification/rc1-local.sh capacity` |
| Q6 Endurance | Telemetry/historian continuity plus scheduled simulator, broker, SIGKILL, disk-pressure and power-cycle recovery | **AUTOMATED / TARGET EXECUTION PENDING** | `scripts/qualification/endurance-faults.sh --hours 2 --interval 60` then 24h, then 72h |
| Q7 Brownfield rehearsal | Shadow parity → commissioning evidence → controlled cutover → rollback/acceptance | **AUTOMATED PASS / MANUAL UAT PENDING** | Automated proof is included in Q2; final operator UAT follows Q3–Q6 |
| Q8 Pilot | Real target hardware / plant pilot | **NOT STARTED** | Requires a selected pilot environment |
| Q9 HA SAT | Leader loss, routed takeover, fencing epoch, write continuity, non-preemptive failback, reverse takeover | **AUTOMATED / COMMISSIONED EXECUTION PENDING** | `scripts/qualification/ha-sat.sh --plan` then authorized execution |

## Execution order

Do not run every expensive gate after every fix. Follow this order for the current RC head:

1. Q4 Browser UAT first. It performs a fresh frontend build and Release host publish, so it is the cheapest broad compile/UI sanity check after qualification-harness changes.
2. Q3 Supply chain only after Q4 is green; this avoids spending time on the production image/SBOM/scanners for a candidate that cannot publish or navigate correctly.
3. Q5a STAB-4 performance.
4. Q5b 5k/20k/50k capacity profile.
5. Fix only release blockers exposed by Q3–Q5, then rerun only the failed gate.
6. Run a 2h soak shakedown on the intended local/edge stack.
7. If the shakedown is clean, run 24h extended soak.
8. Only after those are clean, run the 72h final endurance qualification.
9. Perform final manual brownfield operator rehearsal.
10. Freeze the RC commit and use that exact SHA for a pilot deployment.

## Release blocker policy

A result is an RC blocker when it demonstrates one of the following:

- build/publish or deterministic startup failure;
- authentication/RBAC bypass;
- unsigned/tampered configuration accepted;
- incomplete/partial configuration activation without rollback;
- restore/rollback artifact integrity failure;
- protocol/reconnect path does not recover;
- historian or operational state corruption;
- browser route/action cannot complete its intended workflow;
- HIGH/CRITICAL dependency or image vulnerability that is not explicitly reviewed and accepted;
- capacity tier hangs, exceeds the functional safety bounds, or returns incorrect tag/historian counts;
- endurance run has repeated health failures, runaway memory/thread/queue state, or telemetry/historian stops progressing.

Cosmetic issues, non-blocking warnings, and target-hardware-specific performance observations are recorded separately unless they prevent safe brownfield commissioning or operation.

## Actions usage policy

GitHub Actions is optional for RC qualification and should be used only for targeted evidence. Local qualification is authoritative when Actions quota/observability is unavailable. The local runner writes logs/evidence under `docs/operations/qualification/local/`.

Supported local commands:

```bash
bash scripts/qualification/rc1-local.sh supply
bash scripts/qualification/rc1-local.sh browser
bash scripts/qualification/rc1-local.sh performance
bash scripts/qualification/rc1-local.sh capacity
```

`all` is intentionally available but should normally be reserved for the final candidate after individual gates are green:

```bash
bash scripts/qualification/rc1-local.sh all
```

## Endurance usage

The passive endurance monitor does not mutate Docker state. Start the intended stack normally, then provide its credentials:

```bash
export SOAK_USERNAME='<admin-or-supervisor-user>'
export SOAK_PASSWORD='<password>'
python3 scripts/qualification/soak-monitor.py --hours 2 --interval 60
```

A run shorter than 24h is classified as `SHAKEDOWN`; 24–72h as `EXTENDED-24H`; only a run of at least 72h is `FINAL-72H` evidence.

For the scheduled recovery matrix, use the safety-locked fault runner documented in `docs/operations/endurance-qualification.md`. Always preview it with `--plan` before authorizing execution.

## Capacity interpretation

The 5k/20k/50k fixture persists canonical tags through `ITagRepository.BulkUpsertAsync` and historian rows through `ISqliteBatchWriter.WriteBatchAsync`. It also measures authenticated full `/api/tags/` reads and representative historian-series reads.

It does **not** claim that 50k physical points can all be polled and broadcast at a specific scan rate. Wire-protocol acquisition throughput, requested scan classes, CPU limits, and SignalR fanout depend on the selected edge hardware and must be validated during target-hardware/pilot qualification.
