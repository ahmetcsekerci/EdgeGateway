# Review and development guide

This is a personal portfolio published for recruitment and technical review under the [Portfolio Evaluation License](LICENSE). Start with the [overview](README.md), [architecture](docs/ARCHITECTURE.md) and [installation guide](docs/INSTALLATION.md).

External pull requests are not accepted. For feedback or permission to use the project beyond evaluation, contact the [maintainer](https://github.com/ahmetcsekerci) through the contact information on their profile. Report vulnerabilities privately through [SECURITY.md](SECURITY.md).

The development instructions below are for the maintainer, invited collaborators and permitted private evaluation. Keep changes focused and explain the behavior they improve.

## Before changing code

- Use the SDK in `global.json` and the frontend lockfile.
- Keep protocol, storage and UI changes within their existing project boundaries.
- Preserve authorization, audit logging, device-write checks and backup compatibility.
- Never use a real device or production database for a fault-injection test.
- Keep credentials, runtime databases, logs, private keys and generated bundles out of commits.

## Checks

Run the checks affected by your change:

```bash
python3 scripts/security/check-secrets.py
python3 scripts/ci/check-documentation.py
dotnet restore EdgeGateway.sln
dotnet build EdgeGateway.sln --configuration Release --no-restore
dotnet test tests/EdgeGateway.Core.Tests/EdgeGateway.Core.Tests.csproj --configuration Release --no-build
npm --prefix frontend ci
npm --prefix frontend run lint
npm --prefix frontend run test
npm --prefix frontend run build
python3 -m unittest discover -s tests/qualification -p 'test_*.py'
```

For browser changes, install Chromium once with `npm --prefix frontend exec playwright install chromium`, then run `npm --prefix frontend run test:e2e`. Integration and fault scripts require an explicitly isolated Docker stack; read their usage and preview modes first.

The repository includes CI/release workflow definitions. Their presence does not mean Actions is enabled or that the current commit has passed them. Report the checks you actually ran.

## Changes by invited collaborators

Describe the problem, the resulting behavior and your validation. Include screenshots for visible UI changes and migration/recovery notes for persistence changes. Add a regression test when fixing a security or data-integrity defect.

Build output under `src/EdgeGateway.Host/wwwroot` is generated from `frontend`; do not commit it.

## Security and licensing

Report sensitive issues through the process in [SECURITY.md](SECURITY.md). Do not put credentials or exploit details in public issues. The [evaluation license](LICENSE) does not grant general reuse or redistribution rights. Agree any contribution or broader-use terms with the maintainer before substantial work.
