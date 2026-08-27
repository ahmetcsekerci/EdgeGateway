# Production Support Policy

This document is an operational baseline. Response commitments, service credits, remedies, availability guarantees, and pricing apply only when included in a signed customer order or SLA.

## Eligibility

Production support requires a signed order, a release inside its support window, a verified unmodified release image, operation on the supported platform and sizing envelope, and completed site FAT/SAT evidence. Unsupported modifications or missing evidence may limit diagnosis until the supported state is reproduced.

## Baseline service levels

| Tier | Coverage | Critical response objective | High response objective | Normal response objective |
| --- | --- | ---: | ---: | ---: |
| Standard | Contracted business hours | 4 business hours | 1 business day | 3 business days |
| Business | Contracted extended business hours | 2 hours | 8 business hours | 2 business days |
| Critical Operations | Contract-specific 24x7 coverage | 1 hour | 4 hours | 1 business day |

A response means acknowledgement, initial ownership, and commencement of triage; it does not mean resolution. Coverage timezone, holidays, contacts, languages, on-site service, escalation path, resolution targets, service credits, and exclusions must be stated in the signed SLA.

## Severity

- **Critical:** production outage, unsafe operational impact, confirmed active compromise, or unrecoverable loss of a critical service with no reasonable workaround.
- **High:** severe production degradation, loss of important capability, or high-impact security exposure with a temporary workaround.
- **Normal:** limited degradation, operational question, documentation issue, enhancement request, or an issue with an acceptable workaround.

The support team may adjust severity after validating impact and available mitigations, while recording the reason.

## Customer responsibilities

The customer must maintain authorized contacts, current backups, monitored clocks and certificates, supported versions, and secure remote-access arrangements where contracted. Incident submissions should include the release digest, timestamps with timezone, topology, recent changes, affected protocol/device, logs, audit evidence, and reproduction steps. Secrets and personal or regulated data must be removed or transferred only through an approved secure channel.
