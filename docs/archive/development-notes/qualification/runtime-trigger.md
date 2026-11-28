# RC1 runtime qualification trigger

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../../README.md).

Targeted rerun after qualification-fixture corrections. This run intentionally skips the already-green static gates and executes only the production Docker lifecycle and failure/crash recovery gates: protocol commissioning, restart persistence, XLSX engineering, shadow migration, rollback and accepted cutover rehearsals, signed package trust/staging, coordinated restart-bound activation, verified backup/field-readiness, dependency-aware retirement, simulator/broker recovery, abrupt gateway SIGKILL plus explicit supervisor recovery, and crash evidence.
