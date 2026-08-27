# Third-Party Notices Policy

Every distributable release must include third-party notices derived from the exact artefacts in that release, not from a generic development-branch inventory.

## Release process

1. Generate the SBOMs for the signed container image and release source.
2. Inventory .NET, npm, operating-system, and bundled frontend/runtime components.
3. Collect declared licence identifiers, copyright notices, attribution requirements, and required licence texts.
4. Flag missing/unknown licences, custom terms, and copyleft obligations for human review.
5. Generate `THIRD-PARTY-NOTICES.txt`, bind it to the release version and image digest, and archive it with the SBOM and provenance.
6. Retain the notices for at least the supported lifetime of the release.

Automated metadata is evidence, not legal approval. Missing licence data or unresolved obligations block a commercial release. Final distribution rights and notice wording require owner or qualified legal review.

The automated gate is `scripts/release/generate-third-party-notices.py`. It accepts only an SPDX 2.x JSON SBOM and a digest-pinned release identity, excludes the first-party image identified by the SPDX `DESCRIBES` relationship, produces deterministic output, and emits no notices file when a third-party package has missing/unknown licence data or a `LicenseRef-*` custom licence without an explicit reviewed decision. Review decisions must record `approved: true` and a reason; they are evidence for the release record, not a repository-wide waiver.
