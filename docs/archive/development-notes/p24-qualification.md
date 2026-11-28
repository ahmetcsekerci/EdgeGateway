# P24 Support Bundle Qualification

> Historical development record. These notes describe an earlier revision and its test environment. They are retained for traceability, not as current validation, support commitments or field-release approval. See the [current documentation](../../README.md).

- Status: **FAILED**
- Reason: the dedicated GitHub Actions qualification did not materialize an observable run result or evidence file after the two allowed checks.
- Decision: stop waiting and retain the implemented support-bundle feature for later aggregate CI verification.
- Implemented scope retained: Admin-only ZIP generation, broadened secret redaction, bounded log collection restricted to the gateway data-root logs directory, diagnostics/inventory/module summaries, 25 MB archive limit, automatic temporary archive cleanup and admin UI/download flow.
- Explicit exclusions: SQLite database, historian raw values, user credential material, raw secrets and private signing keys.
