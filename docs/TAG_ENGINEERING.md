# Tag Engineering 2.0

## Boundary, identity, and path

`TagDefinition` remains the only canonical Tag. Its stable `TagId` and row ID survive renames, Asset moves, and address changes. `CanonicalPath` is derived as `Asset ancestor/.../Asset/Tag name` (for example `FrankfurtDC/Cooling/CH01/SupplyTemperature`). It supports engineering, export, search, and collision validation; it is never a foreign key. Paths are recalculated from the current Asset hierarchy and duplicate paths are rejected during planning.

A Tag references the C2 `AssetId`, `DeviceId`, and extensible `SemanticRole`, plus the C4 Southbound Connection in `AdapterInstance`. These remain distinct. Validation rejects Tags contradicting a Device's Asset, Connection, or protocol. Northbound Data Routes continue selecting stable Tags rather than paths.

## Acquisition, historian, quality, and calculations

Persistent Scan Classes are `Fast` (250 ms), `Normal` (1 s), `Slow` (5 s), `VerySlow` (30 s), and subscription-oriented `EventDriven` (no polling interval). Migration assigns legacy `ScanRateMs` deterministically while retaining it for runtime compatibility. OPC UA can honestly use an event-driven class.

Historian Policies are reusable engineering hooks: `None`, `OnChange`, `Periodic`, and `Always`, with enablement, optional deadband/minimum interval, and accepted-quality intent. They do not redesign C9 storage. Optional positive `StaleAfterMs` expresses stale policy. Runtime normalized quality remains truth for bad communication, uncertain, stale/disabled, and calculation failure; engineering invents no quality samples.

Calculated Tags need no physical Connection/address, cannot be writable, retain Asset/Unit/SemanticRole/historian participation, and use the existing expression validator. Physical Tags require a compatible Connection, protocol, and address.

## Shared validation and protocol rules

Manual create/update, bulk planning, CSV, XLSX, and template generation use `TagEngineeringService`. It validates identity/path duplication, datatype, finite scaling/deadband, Scan/Historian policy, Asset/Device/Connection coherence, calculations, and static protocol address shape. OPC UA requires a NodeId such as `ns=2;s=CH01.SupplyTemperature`; Modbus accepts register forms such as `HR40001`; MQTT rejects wildcard/unsafe topics; Sparkplug requires a metric identity. Static validation does not contact equipment.

## Templates

C5 extends C2 Asset Template roles rather than creating an unrelated UDT domain. Each role supplies relative name/SemanticRole, required flag, direction, unit, datatype, and description. An instance binds Asset, Device, C4 Connection, protocol, and role-to-address dictionary. Generic templates never persist a concrete instance address.

Template preview generates deterministic Tag IDs from Asset + Template + SemanticRole. Re-running produces `Unchanged`/`Update`, not duplicates. Missing required addresses, duplicate role/path mappings, and incoherent relationships block apply. A Pump template can contain `RunStatus`, `Fault`, `Speed`, `Current`, `StartCommand`, and `StopCommand`; each Modbus instance binds its own registers and each OPC UA instance its own NodeIds. Preview performs no PLC write.

## Bulk, import, dry-run, and transaction

Bulk editing supports Enabled, Asset, Device, Scan Class, Historian Policy, Unit, Deadband, and SemanticRole, but never blindly rewrites addresses. The flow is selection → validation → field-level preview → confirmation → atomic result.

CSV and XLSX feed one pipeline: `parse → normalize → resolve → validate → change plan → dry-run/diff → transactional apply → audit`. Plans classify each row `Create`, `Update`, `Unchanged`, `Conflict`, or `Invalid`, with field-level old/new differences. A plan fingerprint prevents changes between review and apply. Dry-run only reads. Apply requires the whole plan and uses one SQLite transaction; exceptions roll back Tags, revisions, and batch audit.

### CSV/XLSX schema and security

Both formats use: `TagId, Name, Description, AssetId, DeviceId, SemanticRole, CanonicalPath, Protocol, Connection, Address, DataType, Unit, Writable, ScanClass, ScanRateMs, Deadband, RawMin, RawMax, ScaledMin, ScaledMax, HistorianPolicy, Enabled, IsCalculated, Expression, StaleAfterMs, Metadata`.

CSV is UTF-8/RFC-4180 and XLSX uses the narrow MIT-licensed ClosedXML dependency already declared by the repository. Formula-leading export text is prefixed; formulas/macros are never executed. Input is limited to 10 MiB and 10,000 rows.

Examples: OPC UA uses `OpcUa`, `opc-main`, `ns=2;s=CH01.SupplyTemperature`, `EventDriven`; Modbus uses `ModbusTcp`, `mb-zone-a`, `HR40001`, `Normal`; MQTT uses `Mqtt`, `broker-1`, `plant/ch01/supply`, `EventDriven`; a calculated Tag has no Connection/address, is not writable, and may use `[CH01.Supply] - [CH01.Return]`.

## Audit, impact, delete, APIs, and scale

Every applied batch creates immutable `TagEngineeringBatches` and per-Tag `TagConfigurationRevisions` with actor, time, source, operation, old/new SHA-256 fingerprint, safe summary, and reason. Credentials are not snapshotted.

Impact reports Alarm, SCADA layout, calculated expression, and C4 Data Route references. Admin delete returns `409 Conflict` plus dependencies rather than cascading. High-impact changes remain visible in preview.

`/api/tag-engineering` provides server-paged/filterable Tags (maximum 250/page), policies, validation, bulk preview/apply, CSV/XLSX preview/apply/export, template preview/apply, impact, and safe delete. Viewer reads; Supervisor engineers; Admin deletes. The C3 `tags` module owns it. Filters cover search, Asset, Device, Connection, protocol, SemanticRole, enabled, writable, Scan Class, and Historian Policy.

Engineering → Tags provides CSV/XLSX export, visible validation/diffs, explicit apply, multi-select bulk preview, Asset Template preview, and physical/calculated editors. Bounded pages and import limits support thousands of Tags without rendering an unbounded collection.

## Known limitations

This is static engineering, not C15 commissioning. Reachability/live testing, IEC 61131 UDT compilation, historian storage redesign, Sparkplug datasets/templates, and physical serial qualification remain outside C5. ClosedXML materializes a bounded workbook in memory.
