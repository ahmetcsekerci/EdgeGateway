# Software Supply-Chain Release Gate

The repository defines a `Dependency, SBOM and container security gate`. Run it against the exact candidate before a field evaluation. The workflow's presence is not evidence that Actions is enabled or the current commit has passed.

## Automated controls

The CI gate performs four checks:

1. **NuGet audit** — restore audits direct and transitive packages and treats NU1901–NU1904 vulnerability findings as errors.
2. **npm audit** — production/development dependency graph is checked and the job fails at HIGH or CRITICAL severity. The CI emits package/advisory details as annotations so findings are actionable rather than hidden behind a generic exit code.
3. **SBOM generation** — the built EdgeGateway container produces an SPDX JSON software bill of materials and uploads it as a workflow artifact.
4. **Container vulnerability scan** — the release image is scanned for OS and library vulnerabilities; fixed HIGH/CRITICAL findings block the release.

The image that is scanned must be built from the same commit being qualified. Do not substitute a developer workstation image for release evidence.

## Phase 1B.2 qualification note

The frontend previously declared `xlsx@0.18.5`. Tag-engineering CSV/XLSX import/export is already backend-owned, while the remaining client-side trend export used the package only to write a workbook. The unused parser dependency and its lockfile-only transitives were removed rather than suppressed or exempted, and trend export now writes dependency-free SpreadsheetML that opens directly in desktop Excel.

The browser acceptance suite still needs genuine `.xlsx` payloads to verify the backend import contract. Those fixtures are now embedded as small static, valid OOXML workbooks and decoded with Node's built-in `Buffer`; the test therefore preserves real XLSX coverage without reintroducing the vulnerable spreadsheet package.

The first strict npm gate then exposed two additional HIGH findings. `@playwright/test`/`playwright` was upgraded from `1.54.2` to `1.62.1` to clear GHSA-7mvr-c777-76hp, and the PostCSS transitive `nanoid` lock entry was advanced from `3.3.16` to `3.3.18` to clear GHSA-2v37-7h3g-55p8. Both were remediated in the dependency graph; no vulnerability exception or threshold relaxation was used.

Removal or upgrade of a vulnerable package is not itself sufficient release evidence. Phase 1B.2 is complete only when the complete CI supply-chain job succeeds, including NuGet audit, npm audit, release-container build, SPDX SBOM generation, and the HIGH/CRITICAL container scan.

## Release evidence

Archive or reference the following in the release/change record:

- Git commit SHA;
- successful CI run ID;
- `edgegateway-sbom` SPDX JSON artifact;
- container scan result;
- any approved security exception.

## Exception policy

Do not weaken the global severity threshold to make CI green. If a scanner finding cannot be fixed before an operationally necessary release, record a narrow exception containing:

- CVE/advisory identifier and affected package/image component;
- scanner evidence and detected version;
- whether the vulnerability is reachable/exploitable in the EdgeGateway deployment;
- compensating control;
- risk owner and approval;
- expiration date;
- upgrade/fix target.

Prefer a tool-supported, identifier-specific ignore entry with an expiry/comment where supported. A blanket `ignore` for HIGH/CRITICAL findings is not an acceptable release control.

## SBOM handling

The SBOM is operational evidence, not a secret. It can reveal exact component versions and should therefore be distributed with the same access controls as other detailed system inventory. Keep the SBOM for at least the supported lifetime of the corresponding deployed release so a newly disclosed CVE can be mapped back to installed sites.

## Field vulnerability response

When a new vulnerability is disclosed:

1. identify affected deployed release SBOMs;
2. determine exploitability in the actual EdgeGateway architecture/configuration;
3. prioritize Internet/management-plane and remotely reachable OT-path findings;
4. create a fixed release and rerun the complete release gate;
5. upgrade sites using `upgrade-rollback-runbook.md`;
6. retain evidence of remediation or approved temporary mitigation.
