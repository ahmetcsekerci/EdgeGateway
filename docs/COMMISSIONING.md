# Commissioning

Use the [FAT/SAT commissioning checklist](operations/fat-sat-commissioning-checklist.md) as the acceptance record and the [network/firewall matrix](operations/network-firewall-matrix.md) as the site connectivity record.

At minimum, commissioning must capture the installed image identity, actual ingress address, time source, volume/bind-mount ownership, database diagnostics, backup location, recovery owner, every protocol endpoint and its certificate/authentication mode.

The bundled Mosquitto and plant simulator are development fixtures. They are suitable for proving OPC UA, Modbus TCP and MQTT acquisition paths before real equipment is available, but passing against them does not qualify a PLC, broker, certificate policy, serial interface or plant network.

Do not close FAT/SAT until restart persistence, broker/device interruption recovery, verified backup/restore, alarm behavior, work-order persistence and the site's security controls have evidence. Active/passive deployments require additional split-brain, failover, failback and restored-replica tests. The repository does not establish a qualified HA deployment.
