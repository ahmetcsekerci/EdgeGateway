# Security policy

## Supported releases

EdgeGateway is a portfolio and development project. No production-supported Stable or LTS release or security-response SLA is established by this repository. Fixes are developed on the default branch; deployment-specific qualification remains necessary.

## Reporting a vulnerability

Use GitHub's [private vulnerability reporting channel](https://github.com/ahmetcsekerci/EdgeGateway/security/advisories/new). If it is unavailable, contact the [maintainer](https://github.com/ahmetcsekerci) through the contact information on their profile. Public issues are disabled.

Do not include tokens, passwords, private keys, personal data, sensitive plant details or exploit steps in a public issue. A private report should identify the affected revision, relevant configuration, reproduction steps and observed impact. There is no guaranteed response time.

This reporting policy is not permission to scan, exploit, load-test or disrupt the shared live demo or any other system. Reproduce suspected issues only in a private, isolated environment you are authorized to use, within the [evaluation terms](LICENSE), and keep reports private.

## Credentials and the public demo

The `demo-admin` account is intentionally public and restricted to an explicitly enabled Development deployment. It is not an appropriate account for real equipment or private data.

Keep the demo on an isolated host/network. A shared administrator can change application settings and call enabled integrations. Do not give that environment access to private services, unbounded paid API usage or real industrial control.

Supply real secrets through deployment configuration. Ignore rules reduce accidental commits; they do not remove data already committed or prevent manual overrides.

## If a secret is exposed

1. Revoke or rotate it at its issuer first. Removing text from Git does not invalidate a credential.
2. Remove it from active files and reachable repository history.
3. Check pull requests, logs, artifacts and other copies. GitHub can retain historical objects after a branch rewrite.
4. Review affected service access and billing, then add a regression or scanning rule.

The repository's local scanner is `python3 scripts/security/check-secrets.py`. Use `--history` to include Git history. It detects common credential formats and suspicious literal assignments; it is a focused check, not proof that every vulnerability has been excluded.

## Deployment controls

See [Security hardening](docs/SECURITY_HARDENING.md) for production startup checks, TLS, roles, secret persistence and network restrictions. Dependency/image scans, physical-device tests and recovery exercises must be run against the exact candidate being evaluated.
