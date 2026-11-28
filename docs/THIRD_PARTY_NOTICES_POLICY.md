# Third-party notices

## Current status

The project uses NuGet, npm, operating-system and container dependencies with their own licenses. The [Portfolio Evaluation License](../LICENSE) covers eligible first-party material only. It does not replace third-party terms or restrict rights granted by third-party licenses.

The notices generator is release tooling. Its presence does not mean that a complete, reviewed notices file has been published for the current branch.

## Release process

1. Build the exact candidate and generate an SPDX 2.x JSON SBOM.
2. Run `scripts/release/generate-third-party-notices.py` with the digest-pinned release identity.
3. Review package names, versions, declared licenses, required texts and attributions.
4. Resolve missing, unknown or custom license metadata.
5. Keep the notices, SBOM, image digest and review record together.

Automated metadata is evidence, not legal approval. The generator omits the first-party image described by SPDX, produces deterministic output and refuses unresolved license data unless an explicit reviewed decision is provided. Review its output before distribution.
