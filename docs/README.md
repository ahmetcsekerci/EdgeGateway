# Documentation

Start with the [project overview](../README.md), then choose the guide for your task.

| Task | Guide |
| --- | --- |
| Run the simulator demo or develop from source | [Installation](INSTALLATION.md) |
| Understand the backend, UI, storage and protocol flow | [Architecture](ARCHITECTURE.md) |
| Configure containers, ingress and persistent storage | [Deployment](DEPLOYMENT.md) |
| Configure accounts, certificates and network boundaries | [Security hardening](SECURITY_HARDENING.md) |
| Investigate a runtime problem | [Troubleshooting](SUPPORT.md) |
| Back up or restore data | [Backup and restore](BACKUP_RESTORE.md) |
| Plan an upgrade or rollback | [Upgrade and rollback](UPGRADE_ROLLBACK.md) |
| Evaluate a real equipment installation | [Commissioning](COMMISSIONING.md) |
| Understand current support and release limits | [Release and support status](RELEASE_SUPPORT_POLICY.md) |
| Change code and run checks | [Contributing](../CONTRIBUTING.md) |

## Operational checklists

The [operations directory](operations/) contains procedures for network rules, acceptance testing, MQTT TLS, endurance testing, HA evaluation and release validation. They are instructions for collecting evidence, not a claim that a particular installation has passed.

## Historical records

Previous audit findings, CI trigger notes and test summaries are kept in [the archive](archive/README.md). Their counts and PASS results describe earlier runs. They are not current test results or production approval.

## Terminology

- **Tag:** a named measurement or state, such as temperature or pump status.
- **Historian:** the database of time-stamped tag values.
- **SCADA/HMI:** process screens used to monitor equipment and request authorized controls.
- **OEE:** overall equipment effectiveness.
- **Store-and-forward:** keep records locally and retry delivery to an upstream service.
- **FAT/SAT:** factory and site acceptance testing.
- **HA:** high availability; here, an optional active/passive topology.
