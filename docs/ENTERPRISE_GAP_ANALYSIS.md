# EdgeGateway — Enterprise SCADA Gap Analysis & Roadmap

Assessment against Schneider Citect / AVEVA Plant SCADA / EcoStruxure-class
platforms. Grounded in the current `master` codebase and a live end-to-end run
against the multi-protocol simulator stack (`opc-plc`, `modbus-sim`, `mqtt-sim`).

---

## 1. Verified state (this audit)

| Area | Status |
|---|---|
| Builds | `dotnet build` 0 errors · `dotnet test` **19/19** · `npm run build` 0 errors |
| Simulators | `opc-plc`, `modbus-sim` (stdlib Modbus TCP slave), `mqtt-sim` (mosquitto publisher) all data-generating on `edge-net` |
| Discovery — OPC UA | `opc-plc:50000` → **500 tags**, 0 errors |
| Discovery — Modbus TCP | `modbus-sim:5020` → **32 tags**, 0 errors (after DNS-resolve fix) |
| Discovery — MQTT | `mosquitto:1883` → **9 tags** (numeric→double, JSON→string) |
| Import → SQLite | 7 mixed tags persisted; MQTT-imported tags stream live |
| Runtime | `docker compose up -d --build` → 5/5 containers healthy, WAL journal, no I/O crash, no DI error |
| Protocol adapters | OPC UA, Modbus TCP/RTU, MQTT, Sparkplug B present |
| SCADA/HMI | Designer + kiosk runtime, calculated tags, alarms + SMTP, RBAC + JWT, write audit trail, optional AI (DeepSeek) |

### Bugs fixed this pass
- **Modbus discovery hard-failed on hostnames** — FluentModbus `Connect(string)`
  requires a numeric IP (`"An invalid IPEndPoint was specified"`). Added
  `ModbusEndpoint.Resolve()` (DNS → `IPEndPoint`) and applied it in both
  `DiscoveryScanner` and `ModbusTcpAdapter`.
- **SQLite hardening** — `SqliteConnectionFactory` now negotiates
  `WAL → TRUNCATE → DELETE` (survives Docker Desktop / bind-mount `disk I/O
  error`), guarantees the DB directory exists, and raises `busy_timeout` to 10 s.

---

## 2. Gap analysis (prioritized)

### P0 — Security / safety (do first)

1. **Control-write endpoint is unauthenticated.** `POST /api/tags/{id}/write`
   is not in `JwtAuthMiddleware._protectedPaths` (which covers `/api/private`,
   `/api/admin`, `/metrics`). Verified: an anonymous write request reaches the
   write logic and is gated only by the tag's `writable` flag — a writable tag
   would be commanded with no token. Worse, `userId` comes from the request
   body, so the audit trail cannot prove *who* issued a command.
   **Fix:** put `/api/tags/*/write` behind auth, require an Operator role
   (`RbacAuthorization`), and take the user identity from the JWT subject, not
   the payload.

2. **OPC UA trusts any server by default.** `OpcUa__AcceptUntrustedCertificates=true`
   in compose — acceptable for the simulator, a MITM exposure in production.
   **Fix:** ship a cert trust-store management workflow (import server cert to
   `/data/certificates/opcua-primary/trusted`, default the flag to `false`
   outside Development, add rotation/expiry monitoring).

3. **AI egress governance.** `DeepSeekClient` correctly redacts the key in logs
   and the key lives only in gitignored `.env` — good. But AI features send tag
   names / layout context to `api.deepseek.com`. **Fix:** make AI opt-in per
   deployment, document the egress, and add an allowlist so payloads can never
   go to a non-configured host.

### P1 — Reliability / operations

4. **Discovered Modbus tags don't stream.** Only OPC UA, MQTT and Sparkplug
   adapters are registered; there is no live Modbus adapter instance, so
   imported HR tags persist but never update. **Fix:** register a
   `ModbusTcpAdapter` instance (host/port from config) so import → live works
   like OPC UA/MQTT.

5. **No High-Availability.** Single-node embedded SQLite is a SPOF. **Fix:**
   active/standby with WAL shipping or an external time-series store (e.g.
   TimescaleDB/InfluxDB) for history; leader election so only one node runs
   the alarm engine + SMTP (avoids duplicate notifications on failover).

6. **Unbounded audit/alarm growth.** Retention purges `SensorData` only;
   `tag_write_logs` and `alarm_events` grow forever. **Fix:** age/size retention
   for both, with export-before-purge for compliance.

### P2 — Enterprise polish

7. **Native AOT trim verification.** `PublishAot=true` is set and JSON uses
   source-gen, but there's no gate proving the trimmed binary has no
   reflection-time break. **Fix:** CI job that runs the AOT-published container
   through the discovery + write smoke tests.

8. **RBAC granularity.** Numeric role levels exist; per-tag / per-screen
   authorization and Citect-style operator privilege tiers do not. **Fix:**
   resource-scoped policies (which operator may write which tags / see which
   screens).

9. **Thin automated coverage (19 tests).** **Fix:** integration tests that spin
   up the three simulators (now in compose) and assert discovery + import per
   protocol in CI (testcontainers), plus unit tests for the expression
   evaluator and alarm state machine.

10. **Frontend bundle 1.3 MB (392 KB gzip).** **Fix:** route-level `React.lazy`
    (kiosk/designer/AI split) — matters on constrained plant-floor displays.

---

## 3. Suggested phasing

- **Phase A (security hardening):** P0 items 1–3. Small, high-impact; makes
  supervisory control audit-trustworthy and closes the MITM/egress holes.
- **Phase B (operational completeness):** P1 items 4–6. Live Modbus, retention
  for audit/alarms, and the HA design spike.
- **Phase C (scale & assurance):** P2 items 7–10. AOT CI gate, RBAC scoping,
  simulator-backed integration tests, bundle splitting.

The simulator stack added in this pass (Modbus + MQTT publishers) is the
foundation for Phase C's automated cross-protocol integration tests.
