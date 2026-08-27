# Supported Platform Matrix

This matrix defines the software platforms eligible for production support. It does not replace site-specific hardware sizing, environmental qualification, protocol interoperability testing, FAT, or SAT.

## Supported baseline

| Area | Supported baseline |
| --- | --- |
| Host operating system | Maintained 64-bit Linux distribution capable of running the supported Docker baseline |
| Container architecture | `linux/amd64` and `linux/arm64` release images |
| Container runtime | Docker Engine 27 or newer; Docker Compose v2.32 or newer |
| Persistent storage | Durable local filesystem with working rename, file locking, and `fsync` semantics |
| Operator browsers | Latest two stable Chrome and Edge releases; current Firefox ESR |
| Time | Monitored NTP synchronization on every node |
| TLS ingress | Supplied HAProxy topology or an equivalent qualified reverse proxy; TLS 1.2 or newer |
| MQTT | MQTT 3.1.1 or 5 with TLS or mTLS, subject to broker interoperability qualification |
| OPC UA and Modbus | Supported by the product; device/server interoperability must be proven in the site FAT |

Live SQLite databases on NFS, SMB, or other network filesystems are unsupported unless that exact storage implementation has completed durability and failover qualification. Backup copies may be transferred to remote storage after they are created and verified locally.

## Not currently claimed

Production support is not currently claimed for Windows containers, macOS hosts, 32-bit architectures, Kubernetes/OpenShift deployment, non-Docker container runtimes, or platform combinations outside this matrix. A contract or proof of concept does not silently expand the supported matrix; a new combination requires an explicit qualification record.

Capacity and latency commitments require workload sizing against the customer's device count, message rate, retention period, rules, northbound integrations, and availability topology.
