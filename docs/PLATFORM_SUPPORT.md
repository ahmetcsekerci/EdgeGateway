# Platform status

This page describes the development target and evaluation requirements. It is not a vendor-certified platform matrix.

## Development baseline

| Area | Repository target |
| --- | --- |
| Backend | .NET 8 SDK selected by `global.json` |
| Frontend | Node.js 22.12+ in the Node 22 line; npm lockfile committed |
| Containers | Linux `amd64` and `arm64` build paths in the Dockerfiles |
| Compose | Docker Engine with Compose 2.32+ for the documented overlays |
| Storage | Local filesystem with SQLite-compatible locking, rename and durability behavior |
| Browser | Modern browser with ES modules and WebSocket support |
| Ingress | HAProxy, with explicit TLS termination for production-oriented evaluation |

macOS can run the development stack through Docker Desktop. A host that can build or run the demo is not automatically a validated industrial deployment target.

## Unverified environments

Windows containers, 32-bit systems, Kubernetes, alternative container runtimes, network-hosted live SQLite databases and specific PLC/broker combinations need separate validation. No capacity, scan-rate, latency or uptime guarantee follows from this list.

Evaluate the actual hardware, device count, polling rates, retention, report workload and network before selecting an installation.

## Runtime lifecycle

The source currently targets .NET 8. Microsoft ended .NET 8 support on 10 November 2026. See the [Microsoft lifecycle record](https://learn.microsoft.com/en-us/lifecycle/products/microsoft-net-and-net-core). A supported runtime upgrade, dependency review and full regression/container validation are required before treating a new deployment as security-maintained. The documentation review does not claim that migration has been completed.
