# Canonical Industrial Asset Model

C2 introduces a persistent operational hierarchy without imposing fixed Area/Line/Cell levels.

## Concepts and identity

- A **Site** is a physical operating context with name, description, IANA time zone, location and JSON metadata.
- An **IndustrialAsset** is an operations/maintenance object. It has a stable ID, Site, optional parent, extensible `AssetType`, criticality, nameplate/location fields, optional template and metadata. Names and the computed display path are not identity. Rename, move and parent rename therefore do not invalidate relationships.
- An **IndustrialDevice** is a controller, instrument, gateway or logical field device. It may reference an Asset and an AdapterInstance.
- An **AdapterInstance** remains connection/driver runtime configuration. One Modbus adapter can represent multiple unit-ID Devices; one OPC UA connection can expose multiple Devices and Assets. An Asset can use several Devices.
- The existing **TagDefinition** remains the only Tag entity. Nullable `AssetId`, `DeviceId`, and free-text `SemanticRole` columns join existing engineering tags to the model. Legacy Tags remain valid with all three null.

Hierarchy validation rejects self-parenting, direct/indirect cycles and cross-Site parents. Duplicate sibling names are allowed because IDs are authoritative. Deletion is safe: Sites with Assets, Assets with children/Devices/Tags/Work Orders, Devices with Tags, and assigned Templates return conflict with a dependency explanation.

## Templates and bindings

Asset Templates are reusable semantic expectations, not protocol maps. Each unique role records required/optional status, description, expected read/write direction, engineering unit and datatype. Roles are extensible strings. Tag `SemanticRole` values bind existing Tags to roles; validation reports `Complete` or `Incomplete` and missing required roles. Templates never contain Modbus registers, OPC UA NodeIds or MQTT topics and do not generate Tags or perform PLC writes.

A Pump template might require `RunStatus` and `Fault`, while optionally describing `Speed`, `Current`, `Vibration`, and `StartCommand`. A Chiller can add `Temperature`, `Pressure`, and `Energy`. A Production Line can use `GoodCount` and `RejectCount`. A Modbus Device retains its unit identity on IndustrialDevice and register addresses on Tags. An OPC UA system retains its endpoint on AdapterInstance, logical Device identity on IndustrialDevice, and NodeIds on Tags.

## Operational detail

`GET /api/assets/{id}/operational-detail` correlates Asset-bound Tags with their latest persisted `SensorData`, active records from both current alarm stores, historian availability (sample timestamps), Work Orders, Devices, and AdapterInstance IDs used for diagnostics. Missing telemetry is returned as unavailable rather than fabricated. The Engineering Asset Model UI displays this context and supports Site, Asset create/edit/move/safe-delete, Device/Adapter association, Template roles and Tag semantic mapping (the latter in Engineering → Tags).

## Persistence and migration

SQLite adds `Sites`, `Assets`, `IndustrialDevices`, `AssetTemplates`, and `AssetTemplateRoles`. `Tags` gains nullable `AssetId`, `DeviceId`, and `SemanticRole`; `work_orders` gains nullable `asset_id`. Migration uses `CREATE TABLE IF NOT EXISTS` and additive guarded `ALTER TABLE` operations. It does not reset, drop, reimport, or rewrite existing rows.
