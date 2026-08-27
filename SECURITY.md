# Security Policy

## Supported releases

Security fixes are provided for the current Stable release and for LTS releases that remain inside the support window defined in `docs/LIFECYCLE_POLICY.md`. Preview builds and end-of-life releases are not supported for production operation.

## Reporting a vulnerability

Report suspected vulnerabilities privately through GitHub Private Vulnerability Reporting for this repository. Do not open a public issue or include credentials, customer data, exploit details, or production endpoints in a public channel.

Include the affected version or image digest, deployment context, reproduction steps, observed impact, and any safe supporting evidence. The response team will coordinate a secure evidence-transfer method when larger or sensitive artefacts are required.

## Response objectives

These are operational objectives, not contractual guarantees. Contractual commitments exist only in a signed support agreement.

| Severity | Acknowledgement | Initial triage | Remediation target |
| --- | ---: | ---: | ---: |
| Critical | 1 business day | 2 business days | 7 calendar days |
| High | 2 business days | 5 business days | 30 calendar days |
| Medium | 5 business days | 10 business days | Next appropriate maintenance release |
| Low | 10 business days | 20 business days | Planned backlog or release notes |

Targets may change after impact, exploitability, exposure, and available mitigations are verified. Customers receive mitigation guidance when a safe permanent fix cannot be released immediately.

## Release integrity

Security releases must pass the normal build, test, audit, SBOM, image-signature, and provenance gates. Exceptions require a written owner, compensating controls, an expiry date, and explicit release approval. Credentials and private keys must never be committed to the repository or embedded in release images.
