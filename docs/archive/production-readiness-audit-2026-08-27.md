# EdgeGateway Production Readiness Audit

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../README.md).

**Audit date:** 2026-08-27  
**Scope:** Repository, release build, Docker topology, API, SPA, protocols, persistence, recovery, security controls, operational documentation, and commercial-product readiness.  
**Method:** Source review, clean builds, automated tests, isolated container integration and destructive recovery exercises, browser automation, configuration inspection, and dependency audits. The pre-existing `edgegateway` Compose project and its data were not modified.

## 1. EXECUTIVE SUMMARY

**Technical verdict: BETA. Commercial verdict: DEMO / POC ONLY.**

EdgeGateway has a substantial and unusually broad working core. Its protocol ingestion, historian, alarms, calculated tags, configuration deployment, brownfield migration workflow, backup/recovery evidence, role-based UI, REST API, SignalR stream, data routes, and operational diagnostics are real rather than mocked. The final automated suite passed 409 backend tests, 41 frontend unit tests, and 40 authenticated browser tests. Isolated integration exercises proved live OPC UA, Modbus TCP, and MQTT ingestion, dynamic discovery/import, persistence across restart, configuration signing/tamper rejection, migration cutover/rollback, backup verification, and recovery after abrupt process termination.

The product is not yet production-ready for an industrial customer. The main blockers are absent TLS support in the basic MQTT adapter, incomplete evidence on real controllers and target hardware, no extended soak or fully commissioned two-node HA test, mutable upstream image references, and a field-readiness result that became false after later lifecycle operations because adapters were stopped. Commercial prerequisites—license terms, supported-platform matrix, SLA/support commitments, vulnerability-response policy, and a maintained release channel—also do not exist yet.

The repair pass closed multiple high-impact defects: production could previously inherit Development mode, invalid startup configuration could terminate with a success exit code, direct production containers could fail to create SQLite storage under the non-root user, unknown roles could inherit Viewer permissions, secrets were stored in plaintext, full configuration changes were non-atomic, and bulk tag deletion could partially mutate state or bypass dependency checks.

No known vulnerable NuGet or npm dependency was reported by the configured registries. Container CVE scanning could not be completed because Docker Scout requires account authentication on this host; it is therefore **unverified**, not passed.

## 2. ARCHITECTURE SUMMARY

EdgeGateway is an ASP.NET Core 8 modular monolith hosting a React/Vite single-page application.

1. OPC UA, Modbus TCP, and MQTT adapters are supervised by `AdapterManager`.
2. Measurements enter a bounded ingestion channel and are processed by `IngestionWorker`.
3. Processing applies quality/timestamp handling, deadband, calculated tags, and alarm evaluation.
4. SQLite stores current values, history, configuration, identity, migration, backup, and operational records.
5. REST endpoints expose management/query operations; an authenticated SignalR `EdgeHub` distributes live changes.
6. Northbound delivery supports HTTP store-and-forward, MQTT, and Sparkplug B routes.
7. The React SPA supplies engineering, monitoring, SCADA, reporting, reliability, recovery, commissioning, and migration workflows.
8. HAProxy provides a stable ingress. Optional active/passive services share HA state, while the normal production profile starts standalone unless HA has been commissioned.

The supplied plant simulator publishes 61 correlated tags: 21 OPC UA, 20 Modbus, and 20 MQTT. The default Docker topology is useful for development and demonstrations; the production overlay excludes the bundled simulator and anonymous broker unless explicitly enabled.

## 3. TEST EXECUTION SUMMARY

| Area | Status | Evidence |
|---|---|---|
| Build | PASS | Clean .NET Release build: 0 errors; Vite production build passed. |
| Docker | PARTIAL | Production image built and ran as non-root; fail-closed startup and HTTP health passed. Image CVE scan unavailable without Docker login. |
| Backend | PASS | 409/409 tests passed. |
| Frontend | PASS | 41/41 unit tests; lint 0 errors (14 warnings). |
| Authentication | PASS | Login/logout, invalid credentials, expiry, authorization, password policy, and protected routes exercised. |
| CRUD | PASS | Browser and API CRUD consistency, tag workflows, and XLSX preview/apply passed. |
| MQTT | PARTIAL | Real local broker publish/subscribe and recovery passed; TLS/certificate path is missing. |
| Simulator | PASS | All three simulated protocols and 61-tag topology exercised. |
| Database | PASS | SQLite health, transactions, restart persistence, and unclean-shutdown recovery passed. |
| Persistence | PASS | Dynamic connections/configuration recovered after restart. |
| Recovery | PASS | Simulator restart, broker restart, gateway SIGKILL, telemetry resumption, backup verification, and recovery metadata passed in isolation. |
| Security | PARTIAL | RBAC, headers, throttling, secret protection, password hashing, package signatures, and dependency audits passed; session revocation, MQTT TLS, and image scan remain gaps. |
| Performance | PARTIAL | Liveness across 10 runs: 472 ms minimum, 482 ms median, 569 ms maximum; browser capacity checks passed. No target-hardware sizing or long soak. |
| Browser | PASS | 40 Playwright tests across roles, routes, failures, responsive layouts, reconnect, and 20 navigation cycles. |
| Physical devices | NOT TESTABLE | No PLC, production OPC UA server, field MQTT broker, or target appliance was available. |
| External services | NOT TESTABLE | SMTP, DeepSeek, Cloudflare Tunnel/ZTNA, external TLS termination, and enterprise identity were not provisioned. |
| HA failover | PARTIAL | Topology/configuration reviewed; a commissioned two-member failover/SAT was not available. |

## 4. BUGS FOUND AND FIXED

### BUG-001 — Invalid production startup returned success (Critical)

- **Problem/root cause:** The top-level startup catch logged fatal configuration failures without rethrowing, allowing an orchestrator to interpret a failed process as successful.
- **Fix:** Rethrow after fatal logging.
- **Verification/regression:** Invalid production secrets now produce a non-zero container/process exit; configured startup becomes live.
- **Files:** `src/EdgeGateway.Host/Program.cs`.

### BUG-002 — Base Compose could bypass production hardening (Critical)

- **Problem/root cause:** The base service defaulted to Development, so a release invocation could silently disable production validation.
- **Fix:** Base defaults to Production; the development override explicitly opts into Development. Production interpolation requires real credentials and endpoints.
- **Verification:** Missing production values fail Compose validation; a fully supplied production model validates.
- **Files:** `docker-compose.yml`, `docker-compose.override.yml`, `docker-compose.production.yml`.

### BUG-003 — Production image could not open its database (High)

- **Problem/root cause:** A relative SQLite path resolved in a location unavailable to the non-root runtime user.
- **Fix:** Image-level data, key, report, and purge paths now point at `/data`.
- **Verification:** Rebuilt production image ran as UID 1654 and returned HTTP 200 from `/health/live`.
- **Files:** `src/EdgeGateway.Host/Dockerfile`, `src/EdgeGateway.Host/Dockerfile.dev`.

### BUG-004 — Deployment instances collided and fault tests were over-broad (High)

- **Problem/root cause:** Global container names, fixed ports/subnets, and unscoped kill operations made concurrent stacks unsafe.
- **Fix:** Removed fixed container names, parameterized networking/ports, isolated test project names, and scoped disruption to the test project.
- **Verification:** Integration and failure suites completed without changing the pre-existing stack.
- **Files:** Compose files, HAProxy configuration, `scripts/ci/integration-smoke.sh`, `scripts/ci/failure-smoke.sh`.

### BUG-005 — Services started before dependencies were ready (Medium)

- **Problem/root cause:** Ordering did not guarantee dependency health.
- **Fix:** Added health checks and health/completion-based dependencies.
- **Verification:** Isolated stack startup and restart exercises passed.

### BUG-006 — Security middleware missed short-circuited responses (High)

- **Problem/root cause:** Headers and throttling were registered after paths that could return early.
- **Fix:** Moved security headers and rate limiting ahead of static/authentication short circuits.
- **Verification:** Anonymous 401 responses include CSP, nosniff, frame, referrer, and permissions headers; sustained requests reach HTTP 429.
- **Files:** `src/EdgeGateway.Host/Program.cs`.

### BUG-007 — Unknown roles failed open to Viewer (High)

- **Problem/root cause:** Role lookup used Viewer as a fallback.
- **Fix:** Unknown roles now have no permissions and return 403.
- **Verification:** Dedicated RBAC regression tests pass.
- **Files:** `src/EdgeGateway.Host/Api/RbacAuthorization.cs`, tests.

### BUG-008 — Password storage and input bounds were insufficient (High)

- **Problem/root cause:** Low legacy work factor and unbounded stored/input iteration and length values allowed weak hashes or excessive CPU use.
- **Fix:** PBKDF2-HMAC-SHA256 at 600,000 iterations, 12–128 character policy, salt/hash validation, 2,000,000 stored-iteration ceiling, and opportunistic legacy rehash.
- **Verification:** Password, authentication, migration, and boundary tests pass. This aligns with the current [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html).
- **Files:** `PasswordHasher`, login/user endpoints, UI, tests.

### BUG-009 — Operational credentials were persisted in plaintext (High)

- **Problem/root cause:** Runtime MQTT and data-route passwords were serialized directly.
- **Fix:** AES-GCM protected persistence; list projections redact secrets and expose only `HasPassword`; legacy runtime MQTT plaintext migrates when saved.
- **Verification:** Persistence/security tests confirm ciphertext at rest and usable round trips.
- **Files:** runtime configuration store, SQLite data-route repository, connectivity models, tests.

### BUG-010 — Redaction broke credentialed data-route delivery (High)

- **Problem/root cause:** The delivery worker consumed a redacted list projection, so configured passwords were unavailable at send time.
- **Fix:** Reload the full protected route record before delivery.
- **Verification:** Credentialed route behavior and persistence tests pass.
- **Files:** `src/EdgeGateway.Host/Connectivity/DataRouteService.cs`.

### BUG-011 — Full configuration update was non-atomic (High)

- **Problem/root cause:** Live configuration was mutated before validation and persistence, leaving partial runtime state after an error.
- **Fix:** Build and validate a detached candidate, persist it, then update live configuration/filter state. Shared validation is also used by coordinated activation.
- **Verification:** New invalid-update regression tests prove live state remains unchanged.
- **Files:** API endpoints, `RuntimeConfigValidator`, configuration store/activation, tests.

### BUG-012 — Bulk tag deletion could bypass dependencies or partially delete (High)

- **Problem/root cause:** Per-item deletion interleaved checking and mutation.
- **Fix:** Preflight the entire set, reject conflicts before mutation, then delete in one SQLite transaction.
- **Verification:** Dependency and all-or-nothing regression test passes.
- **Files:** `TagEngineeringService`, API endpoints, tests.

### BUG-013 — Invalid login UX misdiagnosed credentials (Medium)

- **Problem/root cause:** A generic 401 interceptor labeled failed login as an expired session and emitted an expected console error.
- **Fix:** Login bypasses the session-expiry branch and presents an accessible “Invalid username or password” alert.
- **Verification:** Browser test passes without unexpected console errors.
- **Files:** frontend API client, login page, E2E tests.

### BUG-014 — User password UI disagreed with server policy (Medium)

- **Problem/root cause:** UI validation and accessibility states did not reflect the strengthened server contract.
- **Fix:** Enforced 12–128 characters and added dialog/status/alert semantics and accessible close control.
- **Verification:** Unit/browser flows pass.

### BUG-015 — Test harness was non-portable and contaminated local state (Medium)

- **Problem/root cause:** It reused application storage, used BSD-incompatible millisecond formatting, fragile selectors, and a stale JWT after restart.
- **Fix:** Temporary data paths, Node-based timestamps, exact selectors, and bounded reauthentication.
- **Verification:** Full 40-test browser run and isolated integration restart passed.

## 5. UNRESOLVED ISSUES

1. **MQTT TLS is absent.** `mqtts://` does not establish a secured transport in the basic adapter. This blocks use across any untrusted network.
2. **Field-readiness lifecycle discrepancy.** After later migration/configuration lifecycle operations, the final readiness snapshot reported adapters stopped even though earlier restart persistence and telemetry passed. Root cause and intended readiness semantics need resolution.
3. **JWTs remain valid until expiry.** Disabling/deleting a user, changing role, or changing password does not immediately revoke existing eight-hour tokens.
4. **Last-admin protection is not transactional.** Concurrent admin demotion/deletion could pass separate prechecks and remove all administrators.
5. **TLS ingress is external.** Direct production Compose does not terminate TLS; a commissioned reverse proxy/ZTNA and network policy are required.
6. **Rate limiting is per instance/in memory.** HA-wide brute-force protection needs an upstream or shared limiter.
7. **Legacy data-route plaintext is not eagerly migrated.** Existing records become protected when rewritten; an explicit migration should cover all records.
8. **OPC UA code uses deprecated synchronous APIs.** Build warnings and a caught disconnect-path null-reference observed during offline exercises justify modernization and physical-device testing.
9. **Analyzer warnings remain.** Dapper warnings in tag repository/energy code need manual confirmation or correction.
10. **Image provenance is incomplete.** Upstream Compose images are not pinned to immutable digests; no SBOM/signature is emitted; Docker Scout CVE scan was unavailable without login.
11. **No long-duration or hardware evidence.** No 2/24/72-hour soak, constrained-disk test, target CPU/RAM sizing, or real PLC/broker qualification.
12. **Commercial governance is absent.** No license grant, support/SLA terms, supported-platform matrix, lifecycle calendar, or published security-response process.
13. **UI polish debt.** Fourteen non-blocking lint warnings and mixed Turkish/English labels remain.

## 6. TESTS ADDED

- Unknown roles fail closed.
- Password length, hash-format, excessive-iteration, legacy verification, and rehash behavior.
- Invalid configuration cannot partially mutate live runtime state.
- Runtime secret persistence is protected at rest.
- Bulk deletion is all-or-nothing when dependencies exist.
- Invalid login message and password-policy browser checks.
- Reliable responsive, navigation-cycle, recovery, support-bundle, telemetry, API error, timeout, lazy-load, and reconnect flows.
- Isolated multi-protocol commissioning, discovery/import, restart persistence, XLSX, migration, signed package, activation/rollback, backup, security, and retirement smoke path.
- Simulator, broker, and abrupt gateway failure/recovery path.

## 7. SECURITY ASSESSMENT

### Critical

No unresolved Critical application defect was confirmed. Two Critical release-path defects—success exit on failed startup and accidental Development mode—were repaired.

### High

- **Release blocker:** MQTT transport lacks TLS and server-certificate validation.
- Production traffic needs a separately commissioned TLS ingress and segmented OT network. NIST emphasizes that OT security must preserve performance, reliability, and safety while addressing its distinct risk profile ([NIST SP 800-82 Rev. 3](https://csrc.nist.gov/pubs/sp/800/82/r3/final)).
- Container CVEs and provenance remain unverified until an authenticated scanner, SBOM, signatures, and digest pins are integrated.

### Medium

- No immediate JWT revocation.
- Last-administrator mutation race.
- Instance-local rate limiting.
- Legacy route-secret migration is lazy.
- Physical OPC UA certificate/encryption interoperability is unverified.

### Low / Informational

- Browser policy headers are present; CSP should be reevaluated whenever external assets/integrations are added.
- No vulnerable NuGet or npm packages were reported on the audit date; this is a point-in-time result.
- Test-only data-protection warnings are acceptable only in the Testing environment.

**Security conclusion:** suitable for a controlled lab, but not an untrusted or production OT network until the High findings are closed and site security controls are validated.

## 8. RELIABILITY ASSESSMENT

Strengths include bounded ingestion, SQLite transactions, health probes, store-and-forward routing, restart-persistent configuration, backup verification, recovery records, unclean-shutdown detection, and explicit migration rollback. Broker, simulator, and abrupt gateway failures recovered in isolated testing, with telemetry resuming.

The evidence is still short of an industrial availability claim. There is no endurance run, storage-exhaustion test, power-loss appliance test, real-device reconnect matrix, or commissioned dual-node failover. Backups should be copied off-device and restoration rehearsed; both NIST’s [OT Backup Quick Start Guide](https://csrc.nist.gov/pubs/sp/1339/final) and CISA’s [Secure by Demand guidance](https://www.cisa.gov/sites/default/files/2025-01/joint-guide-secure-by-demand-priority-considerations-for-ot-owners-and-operators-508c.pdf) treat recoverability and supplier-supported secure operation as core operational requirements.

**Reliability conclusion:** credible beta-level recovery design with good automated evidence, but insufficient qualification for a plant availability commitment.

## 9. SCORECARD

| Category | Score / 5 | Rationale |
|---|---:|---|
| Functional completeness | 4 | Broad, working industrial feature set; external integrations remain unqualified. |
| Reliability | 3 | Recovery tests pass; no long soak/physical power-loss/complete HA SAT. |
| Security | 3 | Strong repaired controls; MQTT TLS, revocation, image provenance remain. |
| Error handling | 3 | Good UI/API failure coverage; protocol disconnect path needs hardening. |
| Data integrity | 4 | Transactional fixes, SQLite checks, backup/package verification. |
| Performance | 3 | Responsive in lab; no sizing envelope or sustained-load result. |
| Observability | 4 | Health, diagnostics, recovery audit, support bundle, logs. |
| Deployment | 3 | Safer profiles/health gates/non-root; TLS and immutable artifacts external. |
| Upgradeability | 3 | Config packages and rollback exist; release/migration compatibility policy immature. |
| Backup and restore | 4 | Verified mechanisms and guidance; off-device/site drills outstanding. |
| UX | 3 | Very broad and automated; accessibility/localization/polish debt. |
| Documentation | 3 | Architecture and operator guides added; product/support contracts absent. |
| Automated testing | 5 | 490 automated tests plus destructive integration/recovery scripts. |
| Industrial suitability | 2 | No real-device, target-hardware, safety, environmental, or endurance qualification. |
| Maintainability | 3 | Coherent modular structure; large endpoint surface and obsolete APIs add debt. |
| **Total** | **50 / 75** | **66.7% — solid beta, not production release.** |

## 10. COMMERCIAL PRODUCT GAP

### Installation and configuration

There is no signed installer/appliance image, compatibility checker, guided site bootstrap, certificate enrollment, or offline installation bundle. Secrets and production endpoints still depend on operator-managed deployment configuration.

### Operations

The product needs documented service ownership, escalation, maintenance windows, log retention, clock/NTP prerequisites, capacity alarms, disk replacement procedures, and off-device backup automation.

### Security and compliance

Missing elements include a threat model, secure-development evidence, SBOM/signing, vulnerability disclosure and response SLAs, certificate lifecycle, penetration test, identity-provider integration, and site hardening baseline.

### Reliability and lifecycle

There is no published availability objective, qualified hardware list, load envelope, compatibility matrix, release cadence, LTS policy, or demonstrated upgrade path across multiple released versions.

### Supportability

Support bundles exist, but there is no customer entitlement model, remote-support consent/audit workflow, diagnostic redaction contract, ticket integration, runbook ownership, or training/certification program.

### Legal and commercial

No commercial license, EULA, third-party notices workflow, warranty limitation, SLA, data-processing terms, export/compliance position, pricing/entitlement enforcement, or end-of-life policy is present.

## 11. COMPETITIVE INDUSTRIAL PRODUCT REVIEW

EdgeGateway’s strongest positioning is an **industrial edge data acquisition and legacy-SCADA modernization layer**: multi-protocol collection, local historian, alarms/calculations, operational UI, northbound delivery, migration/cutover tooling, and evidence-driven recovery in one deployable unit. Its migration studio, configuration packages, recovery audit, and field-readiness concepts are meaningful differentiators for brownfield work.

It should not currently be marketed as a full SCADA replacement, safety system, PLC/RTU, high-availability historian, or enterprise fleet platform. Mature commercial competitors normally bring years of device matrices, certificate provisioning, immutable signed releases, 24/7 support, redundancy qualification, long-term version compatibility, centralized fleet management, and regulated-industry evidence. EdgeGateway is architecturally promising but has not accumulated that qualification evidence.

## 12. PRIORITIZED ROADMAP

### Phase 0 — Release blockers

1. **MQTT TLS and certificates** — Implement TLS options, CA/client certificate loading, hostname validation, minimum protocol policy, and negative tests. Complexity: medium. Dependency: certificate/secret model. Acceptance: authenticated TLS broker passes; wrong CA/hostname/expired certificate fail closed.
2. **Readiness lifecycle correctness** — Reproduce the stopped-adapter final state, define required state after activation/rollback, and repair orchestration. Complexity: medium. Acceptance: every supported lifecycle sequence ends in the declared commissioned state or an actionable blocker.
3. **Immutable supply chain** — Pin base/runtime images by digest, generate SBOM, scan Critical/High CVEs, sign image and provenance. Complexity: medium. Dependency: registry/CI identity. Acceptance: CI rejects unapproved findings and deployment consumes verified digests.
4. **Identity mutation safety** — Add token/session version revocation and transactional last-admin enforcement. Complexity: medium-high. Acceptance: role/password/disable/delete invalidates tokens immediately; concurrency test preserves one administrator.
5. **Production ingress baseline** — Supply and test TLS termination, OT firewall rules, trusted proxies, and HA-wide throttling. Complexity: medium. Dependency: site architecture. Acceptance: no plaintext administrative/data path leaves the trusted host/network.
6. **Real-site FAT/SAT gate** — Test target PLCs, broker, certificates, time synchronization, disconnect/reconnect, bad quality, and restore. Complexity: high. Acceptance: signed checklist with no Critical/High exceptions.

### Phase 1 — Controlled pilot

- Run a 72-hour minimum soak on target hardware with realistic tag rates, alarm storms, route outage/backlog, storage pressure, restart, and power-cycle scenarios.
- Automate encrypted off-device backups and conduct a bare-device restore drill with measured RPO/RTO.
- Commission two-member HA only if failover, fencing, split-brain prevention, and data consistency pass SAT.
- Deliver installer/site configuration, certificate bootstrap, operator runbooks, rollback package, and support escalation.
- Acceptance: named pilot site meets defined availability, data-loss, performance, security, and recovery criteria.

### Phase 2 — Commercial release

- Publish license/EULA, third-party notices, support tiers/SLA, vulnerability policy, supported hardware/software matrix, release lifecycle, and pricing/entitlements.
- Establish signed release/update channels, compatibility migrations, rollback guarantees, customer-safe diagnostics, localization/accessibility completion, and sizing guide.
- Acceptance: reproducible signed release plus operational, legal, support, and security approval.

### Phase 3 — Industrial hardening

- Modernize OPC UA asynchronous APIs and broaden certificate/device interoperability.
- Prove large store-and-forward backlogs, historian retention, disk-full behavior, clock jumps, network partitions, and HA recovery.
- Add centralized/shared rate controls, stronger certificate rotation, richer metrics, and formal chaos/endurance suites.
- Acceptance: published reliability and scale envelope backed by repeatable tests.

### Phase 4 — Enterprise scale

- Fleet inventory, remote configuration/update orchestration, staged rollout, centralized health/diagnostics, OIDC/AD, tenant/site isolation, and enterprise observability exports.
- Acceptance: multi-site administration and rollback demonstrated under least privilege with full auditability.

## 13. NEXT CODEX EXECUTION PLAN

### Execution 1: Secure MQTT transport

- **Goal:** Remove the clearest network-security blocker.
- **Components:** MQTT configuration/model, adapter construction, secret/certificate storage, UI/API, integration broker fixtures.
- **Approach:** Add explicit TLS mode and trust inputs; never infer security solely from a URI; validate combinations at startup and activation.
- **Tests:** Valid CA, mutual TLS, hostname mismatch, expired/untrusted certificate, plaintext rejection when TLS is required, reconnect and store-forward.
- **Definition of done:** TLS connection passes against a production-like broker and all trust failures stop connection with actionable diagnostics.

### Execution 2: Readiness and configuration lifecycle invariant

- **Goal:** Ensure activation, rollback, cutover, and restart leave adapters/readiness consistent.
- **Components:** coordinated activation, adapter manager, commissioning orchestrator, readiness evaluator, migration workflow.
- **Approach:** Model lifecycle states explicitly and make transitions idempotent; persist intent and reconcile actual adapter state after failure/restart.
- **Tests:** Matrix of apply/stage/activate/restart/rollback/cutover, including injected adapter failures.
- **Definition of done:** No successful operation yields a false readiness result or stopped required adapter; failures produce a precise blocker and recoverable state.

### Execution 3: Session revocation and administrator invariant

- **Goal:** Make identity changes effective immediately and concurrency-safe.
- **Components:** user schema/repository, token claims/validation, user endpoints.
- **Approach:** Add security-version/session-generation claim and transactional administrator-count constraint.
- **Tests:** Existing token after password/role/disable/delete, concurrent demotions/deletes, restart persistence.
- **Definition of done:** Mutated accounts lose access immediately and at least one active administrator always remains.

### Execution 4: Reproducible release pipeline

- **Goal:** Produce a verifiable deployable artifact.
- **Components:** Dockerfiles, Compose manifests, CI, registry metadata, dependency policy.
- **Approach:** Lock dependencies/images, emit SBOM/provenance, scan, sign, and verify before deploy.
- **Tests:** Clean rebuild equivalence, tampered signature, prohibited CVE, rollback to prior signed image.
- **Definition of done:** A fresh environment can verify and deploy only the approved immutable release.

### Execution 5: Qualification harness

- **Goal:** Convert lab confidence into industrial evidence.
- **Components:** target appliance, representative controllers/broker, load/fault generator, metrics/report output.
- **Approach:** Automate 72-hour workload and fault schedule with RPO/RTO, latency, loss, CPU, memory, disk, backlog, and recovery assertions.
- **Tests:** Disconnects, malformed values, alarm storms, disk pressure, process kill, power cycle, clock disturbance, backup restore, optional HA failover.
- **Definition of done:** Signed, repeatable FAT/SAT report meets published operating envelope with zero unresolved Critical/High findings.

## 14. FINAL VERDICT

1. **Is it technically production-ready?** No. It is a strong beta with credible functional and recovery foundations, but secure MQTT, lifecycle readiness, immutable supply chain, and field qualification are release blockers.
2. **Is it safe for pilot deployment?** Not today. It becomes a candidate for a tightly controlled, non-safety pilot after Phase 0 and a site-specific FAT/SAT, with network isolation and a rollback plan.
3. **Is it commercially ready?** No. Licensing, support, lifecycle, security-response, qualification, and release-governance capabilities are absent.
4. **Biggest risk if no new features are added:** field connectivity and recovery behavior would remain insufficiently secured and qualified, creating the possibility of lost telemetry, prolonged outage, or insecure credentials at a customer site.
5. **Top three actions before release:** (a) implement and validate protocol/TLS certificate security, (b) pass target-hardware endurance plus real-device FAT/SAT and close the readiness-state discrepancy, and (c) establish an immutable scanned/signed release and commercial support/security lifecycle.
6. **Verified proportion of existing functionality:** approximately **82% of the functionality reachable in this environment**. This estimate is supported by 490 passing automated tests plus protocol, persistence, migration, backup, and fault-recovery exercises; it explicitly excludes physical devices, external services, production TLS/ZTNA, full HA, target hardware, and long-duration behavior.

The responsible release decision is therefore **BETA / DEMO-POC**, with a path to a controlled pilot once Phase 0 acceptance criteria are met.
