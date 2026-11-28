# Production Hardening Progress

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../README.md).

**Started:** 2026-08-27  
**Target:** independently evidenced 75/75 technical readiness and top commercial verdict.  
**Rule:** a gap is closed only after implementation and regression/integration evidence; scores are not raised by documentation alone.

## Completed in the first hardening increment

### Secure MQTT ingestion

- Production now fails closed unless MQTT TLS and certificate revocation checks are enabled.
- TLS is restricted to TLS 1.2/1.3.
- Broker name, certificate validity, certificate chain, and revocation are validated.
- Private CA trust, explicit TLS target identity, and optional PKCS#12 mutual TLS are supported.
- Client-certificate passwords are AES-GCM protected at rest and write-only through the API/config package boundary.
- Runtime API updates, environment overrides, managed-adapter reconfiguration, signed portable configuration, coordinated activation, and rollback carry the TLS settings coherently.

### Immediate session revocation and administrator invariant

- JWTs contain account ID and security version and are reconciled with the current account on every authenticated request.
- Password, role, enabled-state, and profile security changes increment the version, immediately invalidating prior tokens.
- Deleted, disabled, invalid-role, role-changed, or version-mismatched accounts fail authentication.
- Final enabled-administrator protection is enforced inside the SQLite mutation, not with a race-prone read-before-write check.
- A concurrent-demotion regression proves two administrators cannot both be demoted.

### Lifecycle/readiness qualification

- The field lifecycle gate now waits for asynchronous protocol reconnection after restart-bound activation.
- The isolated end-to-end result converged to `ready=true`, `securityReady=true`, with no readiness blockers.

### Release pipeline consistency

- CI and documented source requirements now use Node.js 22 consistently.
- The existing CI supply-chain gate restores/audits dependencies, builds the production container, emits an SPDX SBOM, and fails on fixable High/Critical Trivy findings.
- All Node/.NET SDK/runtime base images are pinned to approved multi-architecture SHA-256 manifest digests.
- Release publication now builds and pushes the image once, emits BuildKit SBOM/max provenance, creates a GitHub/Sigstore-backed registry attestation, verifies it inside the release job, and publishes the digest-only deployment reference.
- Deployment verification rejects mutable tags and requires a valid `name@sha256:digest` attestation bound to the source repository.

### Northbound MQTT and Sparkplug trust

- Primary MQTT ingestion, Sparkplug B adapters, MQTT publishers, and Sparkplug B publishers now share one TLS 1.2/1.3 certificate-validation implementation.
- Northbound routes support private CA trust, explicit certificate hostname, optional PFX mutual TLS, and revocation checking.
- Client-certificate passwords are AES-GCM protected at rest, redacted from list/API output, and represented as target-side secret requirements in portable packages.
- Field readiness blocks enabled plaintext northbound MQTT/Sparkplug routes and missing client-certificate passwords.

### TLS ingress and network trust boundary

- Direct production ingress now requires a mounted certificate/private-key PEM bundle and terminates only TLS 1.2+ on the public listener.
- Caller-controlled forwarding headers are overwritten; client address and scheme are accepted for one hop only from the fixed HAProxy address.
- Production startup requires HTTPS enforcement and an exact trusted proxy, while Kestrel rejects plaintext non-health traffic with HTTP 426.
- The gateway/backend proxy network is Docker-internal and excludes broker/simulator workloads.
- HAProxy configuration and the complete production Compose overlay were validated with a generated certificate bundle.

### OPC UA asynchronous lifecycle modernization

- Session creation/close, application stop, configuration validation, endpoint discovery, node browsing, historical reads, batch value reads, subscription create/delete/remove, and write-path type reads now use cancellation-aware asynchronous SDK APIs.
- OPC UA SDK telemetry context is explicitly supplied to application and session-factory construction.
- Production OPC UA adapter/discovery code now builds without deprecated SDK API warnings.
- Clean ARM/ReadyToRun startup now uses an evidence-based health polling budget instead of allowing a dependent Compose service to make a premature unhealthy decision.
- Discovery/import/telemetry, restart persistence, migration/cutover, signed activation/rollback, backup/readiness, and retirement passed after the migration.
- The software qualification simulator can now expose a Basic256Sha256/SignAndEncrypt-only endpoint with writable and historized qualification data. Its safety-locked matrix pins the server certificate, exercises browse/write/read/history, rejects a wrong certificate, rotates the server certificate, rejects the stale pin, and proves reconnect with the new pin.

### Clean release-build and AOT data integrity

- Debug and Release solution builds complete with zero warnings and zero errors.
- Dapper AOT tuple binding is explicitly name-based for the energy calculation query.
- Bulk tag upsert exposes its complete parameter contract to static analysis and now persists raw/scaled engineering ranges that were previously omitted from its runtime parameter object.
- A database regression test proves the full scaling contract survives bulk upsert and reload.
- Frontend lint, unit tests, TypeScript compilation, and production bundling complete without warnings; Vite configuration is compatible with the native config loader.
- CI rejects every backend compiler/analyzer warning and every frontend lint warning instead of allowing warning debt to accumulate.

### Endurance fault qualification automation

- The soak monitor now records readiness, disk utilization, database count-query health, resource bounds, telemetry/historian progress, and endpoint latency in machine-readable evidence.
- A safety-locked runner schedules simulator restart, broker restart, abrupt gateway SIGKILL, bounded disk pressure, and full Compose power-cycle simulation while measuring recovery time.
- The runner requires an explicit Compose project and fault-injection acknowledgement, caps temporary disk allocation, and cleans it on exit.
- A short hermetic fake-gateway test exercises the monitor and evidence contract in CI; the 72-hour target-hardware run remains pending external execution.

### Off-device restore verification

- Exported backup/database metadata pairs can now be copied to independent storage and revalidated after transfer.
- The qualification checks SHA-256 before and after transfer, opens the restored copy read-only with an independent SQLite runtime, runs `quick_check`, inventories schema/tag content, measures RTO, and emits machine-readable evidence.

### HA failover/SAT automation

- A safety-locked SAT runner now validates two-member election, abrupt leader loss, routed passive takeover RTO, fencing epoch advancement, leader-only write continuity, non-preemptive failback, and reverse takeover.
- Both members are restarted on exit and machine-readable event/summary evidence is emitted; independent-host commissioned execution remains pending.

### MQTT TLS negative trust regression

- Private-CA validation now has explicit regression coverage for a valid configured root, an unrelated/rogue CA, and hostname mismatch; malformed chain inputs fail closed instead of escaping the connection callback as exceptions.
- An isolated live Mosquitto matrix proves mutual TLS success, missing-client-certificate rejection, wrong-CA rejection, hostname mismatch rejection, and reconnect after server-certificate rotation.
- Locally issued expired and not-yet-valid broker certificates are rejected before chain acceptance; revoked, unknown, and offline revocation states are explicitly fail-closed whenever revocation checking is enabled.

### Commercial and release governance baseline

- Supported-platform, release-lifecycle/EOL, vulnerability-response, production-support, and third-party-notices policies are now explicit and cross-linked from the release policy.
- Commercial release approval has an auditable checklist covering licensing, customer terms, privacy/export review, exact-release notices, support channels, qualification evidence, and signed supply-chain artefacts.
- Repository policy remains deliberately separate from legal approval: no licence, warranty, SLA, or redistribution right is claimed until the responsible owner and qualified counsel approve it.

### Full signed configuration lifecycle

- Restart-bound signed activation coordinates database-backed configuration, portable runtime settings, and Published SCADA engineering revisions against one reviewed semantic target.
- Removed identities are disabled/archived and recorded in the retirement ledger while history-bearing rows and SCADA revision evidence remain intact.
- Runtime and database commits share a durable transaction journal and verified rollback artefacts; interrupted startup restores both layers before workers start.
- Direct regressions prove tag/SCADA retirement, active-projection exclusion, replacement traceability, and explicit reactivation.

### Exact-release third-party notices

- SPDX 2.x package licence evidence is converted into a deterministic notices inventory bound to the exact image digest and SBOM SHA-256.
- Missing, unknown, and custom `LicenseRef-*` licence conclusions fail closed unless an explicit package/SPDX-ID review decision records approval and rationale.
- CI and signed-release workflows archive the SBOM and generated `THIRD-PARTY-NOTICES.txt` together; unresolved licence evidence blocks publication.

### Verified RC evidence bundle

- One release command validates and packages the immutable image reference, source commit, provenance reference, SBOM, digest-bound notices, release notes, rollback guide, platform matrix, lifecycle channel, and support-end date.
- The manifest records SHA-256 and byte length for every artefact; mismatched notices/SBOM/image identities, invalid versions, missing files, or undersized Stable/LTS support windows fail closed.
- ZIP metadata and ordering are normalized so identical inputs and release timestamps produce byte-identical RC bundles.

### Abuse-case DAST and import fuzzing

- The isolated integration stack now runs negative HTTP probes for anonymous admin access, invalid bearer tokens, forwarding-header spoofing, hostile CORS, TRACE, encoded traversal, and mandatory security headers.
- Signed configuration envelopes have explicit identity/profile and 16 MiB payload bounds; deterministic malformed-envelope fuzzing proves rejection without parser/cryptography exceptions.
- Backup metadata is bounded to 64 KiB; random malformed and oversized metadata is rejected without changing the backup database.

## Verification evidence

- Backend: **431/431 passed**.
- Qualification policy/automation tests: **15/15 passed**.
- Frontend: **41/41 passed**, lint has zero errors, production bundle passed.
- Real isolated protocol/lifecycle test: OPC UA, Modbus TCP, MQTT, discovery/import, telemetry, restart persistence, migration, cutover, signed package, activation/rollback, backup, final readiness, security, and retirement passed.
- Failure test: simulator restart, broker restart, abrupt gateway SIGKILL, crash evidence, SQLite integrity, and telemetry recovery passed.
- Production image: builds, runs as non-root UID 1654, becomes Docker-healthy, and returns liveness HTTP 200.
- Negative production image: plaintext MQTT configuration exits non-zero and reports the TLS requirement.
- Default user stack remained running and was not mutated.

## Still required before a defensible 75/75

1. Repeat the automated MQTT TLS matrix against the selected customer broker and site PKI, adding expired/revoked certificate and CRL/OCSP availability evidence.
2. Execute the OPC UA real-device interoperability matrix, including secure endpoints, certificate rotation, reconnect, browsing, subscriptions, writes, and historical access.
3. Execute the automated endurance, off-device restore, and HA SAT gates on commissioned target hardware, then complete physical power-removal, performance sizing, independent failure-domain checks, and operator sign-off.
4. Keep the warning-free backend/frontend CI release gate green as dependencies and platform targets evolve.
5. Obtain owner/counsel approval for the commercial licence/EULA and contract-specific SLA, remedies, pricing and data terms; generate exact-release notices; and establish the staffed customer release, support, and private security channels.

The initial 50/75 audit score is intentionally not overwritten yet. A new score and verdict require completion of the remaining engineering work plus external hardware, PKI, HA, operational, and commercial evidence.
