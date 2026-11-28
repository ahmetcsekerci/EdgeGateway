# Release lifecycle

## Current status

The default branch is a development snapshot. This repository does not currently establish a maintained Stable release, an LTS release or a guaranteed maintenance window.

Release metadata, compatibility checks and signing/SBOM tooling are implemented. A tooling capability is separate from a published, validated release.

## Future release channels

| Channel | Intended meaning if adopted |
| --- | --- |
| Preview | Evaluation build with no production support commitment |
| Stable | A specifically qualified release with an explicit maintenance policy |
| LTS | A specifically designated release with an explicit longer maintenance policy |

A future release must state its source commit, immutable image digest, schema version, known issues, qualification results and maintenance end date. Any support duration must be stated for that release rather than inferred from this document.

## End of life

No calendar-based end-of-life promise is made for development snapshots. Keep the source commit and dependency inventory for any installed evaluation build so that known issues can be traced.

## Upgrade and rollback

Version/schema checks can reject incompatible startup. Take a verified backup and follow [Upgrade and rollback](UPGRADE_ROLLBACK.md); do not assume an older binary can use a newer database.
