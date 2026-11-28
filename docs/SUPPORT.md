# Troubleshooting

## First checks

1. Check `docker compose ps` and the gateway/router health state.
2. Query `/health/live` and `/health/ready` through the configured ingress.
3. Review `/app/system/diagnostics`, `/app/engineering/connectivity` and adapter counters.
4. Review project-scoped logs with `docker compose logs --tail=250 edge-gateway edge-ha-router`.
5. Confirm disk capacity, volume ownership, time synchronization, DNS and the exact PLC/broker route.

Do not run `docker compose down -v`, delete recovery/release markers or edit the live SQLite database as a troubleshooting shortcut. Capture evidence first. The application log is retained under `/data/logs`; container console logs use size/count rotation in Compose.

## Information for an issue

Collect the installed image digest/version, Compose files and profiles, sanitized configuration, timestamps/timezone, health responses, relevant bounded logs, adapter diagnostics, database/backup verification state and exact reproduction steps. Remove passwords, tokens, private keys and sensitive plant data before sharing. The application includes an administrator support-bundle workflow; review its contents under the site's data-handling policy before export.

Physical PLC behavior, proprietary drivers, customer certificates, firewall policy and external services require site access and cannot be proven by the bundled simulator.
