# EdgeGateway Network & Firewall Matrix

Use this document during FAT/SAT and before connecting a gateway to an OT network. The default posture is **deny by default**: allow only the exact source, destination and port required by the commissioned plant.

## Trust zones

| Zone | Typical members | Rule |
|---|---|---|
| Operator / Management | HMI workstations, engineering laptops, management clients | May reach the published EdgeGateway web endpoint only. |
| Edge runtime | EdgeGateway, HAProxy/router, optional passive gateway | Never expose database, HA coordination files or container-internal service ports directly. |
| OT control | PLCs, OPC UA servers, Modbus devices, field gateways | EdgeGateway initiates protocol sessions to explicitly commissioned endpoints. |
| IIoT / Messaging | MQTT broker | EdgeGateway connects only to the configured broker. |
| Enterprise services | SMTP relay, DNS, NTP, approved northbound APIs | Outbound access only when the related feature is configured. |
| Internet | Public networks | No general-purpose access is required for normal plant acquisition. Allow only explicitly approved destinations. |

## Commissioning matrix

All ports below are examples/defaults from the development stack unless marked as standards. **The configured endpoint is the source of truth for a field installation.**

| Flow | Source | Destination | Protocol / default | Direction | Required? | Field rule |
|---|---|---|---|---|---|---|
| Web UI / REST / SignalR | Operator / management client | Published EdgeGateway endpoint | TCP 443 recommended in Production; development stack publishes 8080 | Inbound to edge | Yes | Restrict to approved management/operator subnets. Do not expose container port 8080 directly to untrusted networks. |
| OPC UA | EdgeGateway | Configured OPC UA server / PLC | TCP, commonly 4840; simulator uses 50000 | Edge → OT | If used | Permit only configured server IPs and ports. Production should use trusted certificates/security policy appropriate to the PLC. |
| Modbus TCP | EdgeGateway | Configured Modbus device | TCP 502 standard; simulator uses 5020 | Edge → OT | If used | Permit only commissioned device IPs. Never expose Modbus to enterprise/Internet zones. |
| MQTT | EdgeGateway | Configured broker | TCP 1883 plaintext or 8883 TLS commonly | Edge → broker | If used | Production startup requires TLS and revocation checks; configure broker authentication. Restrict broker destination explicitly. |
| SMTP | EdgeGateway | Approved mail relay | TCP 587 STARTTLS commonly; 25 only for approved internal relay | Edge → enterprise | Optional | Do not permit arbitrary SMTP egress. |
| DNS | Edge host/container runtime | Approved DNS resolver | UDP/TCP 53 | Edge → infrastructure | Environment-dependent | Restrict to site resolvers. |
| NTP | Edge host | Approved time source | UDP 123 | Edge → infrastructure | Strongly recommended | Accurate time is required for alarms, historian, audit and certificates. |
| Northbound route/API | EdgeGateway | Explicitly configured enterprise/cloud target | Endpoint-specific | Edge → enterprise | Optional | Create one rule per configured route; route failure must not stop local acquisition. |
| HA router → gateway member | Edge HA router | Active/passive gateway | TCP 8080 inside edge network | Internal edge only | All Compose deployments | Do not route this network externally. |
| HA coordination / replication | Gateway members | Shared HA volume/path | File/shared-volume access, not a public TCP service | Internal edge only | HA only | Shared path must be accessible only to gateway members and storage-init/runtime identities. |

## Production firewall acceptance criteria

- No inbound rule exists for SQLite, HA coordination state, Docker daemon/socket, MQTT simulator, Modbus simulator or OPC UA simulator.
- The browser/API endpoint is reachable only from approved operator/management networks.
- PLC/broker rules are destination-specific rather than broad OT-subnet egress where the site firewall supports it.
- DNS, NTP, SMTP and northbound egress are destination-specific.
- Development simulator ports are not published in a Production deployment.
- A packet capture or firewall log during SAT proves the expected connections and shows no unexplained recurring denied flows.
- The final matrix is stored with the site commissioning package, including actual IP/FQDN, port, TLS mode, owner and approval reference.

## Site-specific sign-off table

| Purpose | Source CIDR/IP | Destination IP/FQDN | Port / protocol | TLS/security mode | Owner | FAT | SAT |
|---|---|---|---|---|---|---|---|
| Edge web endpoint |  |  |  |  |  | ☐ | ☐ |
| OPC UA |  |  |  |  |  | ☐ | ☐ |
| Modbus TCP |  |  |  |  |  | ☐ | ☐ |
| MQTT |  |  |  |  |  | ☐ | ☐ |
| SMTP |  |  |  |  |  | ☐ | ☐ |
| DNS |  |  |  |  |  | ☐ | ☐ |
| NTP |  |  |  |  |  | ☐ | ☐ |
| Northbound route(s) |  |  |  |  |  | ☐ | ☐ |
