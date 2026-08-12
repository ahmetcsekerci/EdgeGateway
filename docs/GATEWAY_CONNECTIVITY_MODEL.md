# Gateway Connectivity Model

## Product boundary and flow

EdgeGateway distinguishes **Southbound Connections** from **Northbound Data Routes**. A Connection acquires data from industrial equipment; an `IndustrialDevice` is the logical controller/instrument associated with that connection; an Asset is the operational object; and a Route exports explicitly selected normalized Tags. The local-first flow is devices → Connections → normalization → Tags → historian/alarms/SCADA → Data Routes.

`AdapterInstance` remains the additive, installation-compatible persistence entity for a Southbound Connection. Existing `/api/adapters` routes remain valid; `/api/connectivity/connections` is the product-language alias. The connectivity C3 module owns both connection lifecycle and isolated delivery workers; it does not create another module system.

## Southbound runtime maturity

| Client | Implemented runtime | Current limitation |
|---|---|---|
| OPC UA | Secure client session, subscriptions/monitored items, NodeId/status/timestamp handling, reconnect, discovery and historical browse support | Trust remains configuration-driven; production never implicitly enables untrusted-certificate acceptance. No northbound server. |
| Modbus TCP | Polling, Unit ID, typed register validation, reconnect, quality failure and existing fenced write path | Integration qualification uses the CI simulator; advanced multi-rate bus scheduling is not claimed. |
| Modbus RTU | Serial lifecycle, Slave ID/register configuration and polling implementation | PTY/unit evidence is not hardware serial qualification. |
| MQTT Subscriber | Broker subscription, topic mapping, QoS 1 subscription, malformed-payload isolation and reconnect | The scalar/JSON numeric mapping subset is supported; it is not a general schema registry. |
| Sparkplug B | MQTT client plus real Tahu-wire protobuf for node/device birth/data/death topics, sequence and scalar metrics | Scalar Double profile only; no certification claim, dataset/template/property support, or remote command backdoor. |

`NormalizedTelemetry` is the protocol-neutral contract: Tag/value/quality, gateway and source timestamps, protocol, Connection, optional IndustrialDevice, and source status/provenance. The existing immutable `TagValue` remains the live ingestion carrier and already separates source/gateway timestamps, quality reason, sequence and source identity. Historian, alarms and SCADA remain independent of protocol DTOs.

Connection health uses `Healthy`, `Degraded`, `Faulted`, `Unknown`, and `Disabled` at the product boundary, derived from live adapter health/counters rather than configuration existence. Existing adapter diagnostics add subscribed Tag count, successful/failed reads and last successful communication. Endpoints and health never return protocol passwords.

## Northbound Data Routes

A persistent `DataRoute` has a type, redacted destination, explicit selection, route-local mappings, bounded batch/backlog settings, retry interval, cursor, configuration version and operational health/counters. No route exports all Tags implicitly: at least one Tag, Device, Asset, or Semantic Role selector is required. A mapping changes only an external metric/topic name, never the canonical Tag.

Supported types:

* **HTTP Store-and-Forward** reads durable ordered `SensorData` row IDs and uses `HttpStoreAndForwardTarget`. The receiver must return a matching `X-EdgeGateway-Ack-Last-Id`; any 2xx without that exact ACK fails closed. Cursor advancement occurs only after ACK and survives restart. Duplicate delivery is possible after ambiguous failures (at-least-once).
* **MQTT Publisher** emits JSON telemetry to a mapped topic with configured TLS, authentication, QoS and retain choice. Selection is persistent. Delivery uses bounded historian batches and a persistent cursor. Broker failure affects only the route; retries may duplicate the last ambiguous batch.
* **Sparkplug B Publisher** emits actual Sparkplug protobuf NDATA on `spBv1.0` topics with scalar Double metrics. The existing adapter supplies birth/death lifecycle capabilities, while route export currently promises the bounded NDATA scalar profile—not certification or the entire Tahu model.

Invalid configuration is rejected before persistence. Runtime delivery errors are categorized as transient, invalid data, configuration, authentication or remote rejection. Health exposes backlog, oldest pending record, success/failure, delivered/rejected/dead-letter counters and safe error text. The queue is the bounded durable historian query, not an unbounded in-memory channel. Poison-data accounting is persistent; no record is silently discarded. Permanently invalid mappings must be corrected or disabled and are visible as faulted/dead-letter state.

## Failure and control boundaries

Every route is delivered independently in `DataRouteWorker`; an exception is caught and recorded per route. It cannot terminate adapter acquisition, historian persistence, alarm evaluation, SCADA SignalR, or another route. Likewise adapter startup/retry is isolated per connection. MQTT inbound parsing catches malformed payloads. Structured lifecycle logs identify Connection/Route IDs but never passwords, tokens, private keys, credential query strings or full user-info URLs.

Routes are outbound telemetry delivery only. They never call `TagWriteService`, issue PLC writes, mint SBO tokens, or bypass RBAC, HA fences, interlocks or audit. Existing MQTT/Sparkplug commands remain subject to the existing safe control path; C4 adds no remote actuator API.

## APIs and engineering workflow

Backward compatible `/api/adapters` APIs remain. Canonical surfaces are `/api/connectivity/connections`, `/api/connectivity/connections/{id}/health`, and CRUD/health/test under `/api/data-routes`. Native ASP.NET Core fallback authorization remains authoritative; Engineering pages are Supervisor-gated and destructive user/identity functions remain Admin-gated. Types are registered in the source-generated JSON context.

Engineering now presents Connections, Devices and Data Routes as separate destinations. Data Routes supports create/edit/enable/disable/delete, explicit selection, mapping, delivery bounds, safe destination tests, redacted health and counters. Existing Device association and Connection commissioning/discovery remain intact.

## Evaluated deferrals

**OPC UA Server:** the repository depends on OPC Foundation client/configuration packages but contains no production server host, namespace/address-space ownership, server certificate lifecycle, user authorization, audit integration or conformance harness. Exposing an insecure partial server would be irresponsible. It is intentionally unsupported and is not shown as a Route type.

**Siemens S7/S7+:** possible community paths include S7.NetPlus (MIT, classic S7 communication) and Sharp7 (LGPL/native lineage), but neither provides Siemens-certified S7+ engineering/security semantics within the current dependency and simulator strategy. S7+ is proprietary and modern PLC security, licensing, supported-family evidence and deterministic CI qualification are unresolved. C4 therefore adds no S7 claim or raw protocol implementation.
