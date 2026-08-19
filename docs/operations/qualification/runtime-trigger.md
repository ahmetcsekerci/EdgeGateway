# RC1 runtime qualification trigger

Targeted rerun after qualification-fixture corrections. This run intentionally skips the already-green static gates and executes only the production Docker lifecycle and failure/crash recovery gates: protocol commissioning, restart persistence, XLSX engineering, shadow migration, rollback and accepted cutover rehearsals, signed package trust/staging, coordinated restart-bound activation, verified backup/field-readiness, dependency-aware retirement, simulator/broker recovery, abrupt gateway SIGKILL plus explicit supervisor recovery, and crash evidence.
