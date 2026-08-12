# Release and support policy foundation

Releases use semantic versions and publish build commit/schema compatibility metadata. Patch releases contain compatible fixes; minor releases may add compatible schema/features; major releases may require a documented migration. Security fixes are prioritized by exploitability and industrial impact. Supported version windows and response-time contracts are established per distribution agreement; no implicit SLA is created by this repository.

Every release must pass backend, frontend, protocol integration and recovery gates. Release notes must state migrations, upgrade/rollback limits, known issues and checksums. Configuration packages are signed and rejected on invalid signature, target, compatibility or preflight.
