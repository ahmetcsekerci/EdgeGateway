# High-availability SAT qualification

The HA SAT runner validates the application-level active/passive contract through the stable HAProxy endpoint. It is destructive to process availability and must run only on an explicitly selected disposable or authorized commissioning stack.

Preview without changing state:

```bash
scripts/qualification/ha-sat.sh --plan
```

Execute on a two-member HA stack:

```bash
export COMPOSE_PROJECT_NAME='edgegateway-ha-sat'
export SOAK_USERNAME='<qualification-admin>'
export SOAK_PASSWORD='<password>'
export HA_SAT_BASE_URL='http://127.0.0.1:8080'
export HA_SAT_MAX_RTO_SECONDS='45'
export HA_SAT_FAULT_INJECTION='I_UNDERSTAND'
scripts/qualification/ha-sat.sh
```

The runner proves exactly one elected leader, kills it without graceful shutdown, measures routed passive takeover, requires an increased fencing epoch, executes a verified leader-fenced backup through the stable endpoint, restarts the old leader and rejects preemptive failback, then performs the reverse takeover and checks another epoch increase. It always attempts to restart both members and writes `events.ndjson` plus `summary.json` under `docs/operations/qualification/local/ha-sat/`.

Container SAT proves the software election/routing/fencing contract. Final commercial HA evidence still requires independent hosts, independent power/network failure domains, commissioned shared storage, real firewall paths, operator witness/sign-off, and the restore-to-authoritative-replica scenario in the FAT/SAT checklist.
