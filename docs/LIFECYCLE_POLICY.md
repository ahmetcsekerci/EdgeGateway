# Release Lifecycle and End-of-Life Policy

## Release identity

Every customer release is identified by an immutable container digest. Mutable tags are convenience pointers only and must not be used as the sole production evidence. Releases use a `major.minor.patch` product version and declare their database schema version.

## Channels and maintenance windows

| Channel | Intended use | Maintenance window |
| --- | --- | ---: |
| Preview | Evaluation and pre-production validation | No production support commitment |
| Stable | Normal production adoption | 12 months from release |
| LTS | Long-lived production estates selected for LTS | 24 months from release |

Security support follows `SECURITY.md`. An LTS designation must be present in the release record; it cannot be inferred from deployment duration.

## End of life

The planned support-end date is published with each Stable or LTS release. The project targets at least six months' notice before planned end of life. An emergency upstream dependency, legal, or security condition may require a shorter window; in that case the release notice must describe the reason, mitigation, and migration path.

After end of life, new fixes, compatibility work, and incident response are not guaranteed. Customers must upgrade to a supported release before production support resumes.

## Upgrade and rollback

Each release declares supported source versions, schema transitions, backup prerequisites, known incompatibilities, and rollback instructions. Downgrade is supported only for explicitly listed version pairs and only through the documented, tested backup/restore path. A database schema must never be assumed backward compatible.

## Required release record

Each production release publishes and archives:

- product version, image digest, source commit, and release date;
- release notes, known issues, and supported upgrade paths;
- schema version and migration/rollback procedure;
- SBOM, provenance, and signature-verification instructions;
- supported platform reference and planned support-end date.
