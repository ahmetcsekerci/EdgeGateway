# SCADA Engineering Studio 2.0 (C6)

## Architecture and lifecycle

`ScadaScreen.Id` is stable and independent of its mutable name. A screen records description, type, explicit canvas resolution, metadata, draft and published revision pointers, timestamps, and publisher. Every save appends an immutable fingerprinted revision. **Draft** is editable, **Validated** has passed the authoritative backend validator, and **Published** is the sole source returned by `/api/scada/runtime/screens/{id}`. Save and validate never move the published pointer. Publish validates first and changes that pointer transactionally; a failure leaves the prior pointer untouched. Rollback copies an old immutable payload into a new revision and publishes that revision, retaining the complete audit trail.

Legacy `scada_layouts` are additively captured as revision 1 (Published) and remain intact for compatibility. New C6 tables never reset Tags, Assets, Devices, Connections, Routes, alarms, historian, users, work orders, dashboards, or layouts.

## Engineering workflow

The desktop Studio has a library, zoomable/pannable and grid-snapped canvas, contextual inspector, Layers tree, top toolbar, and validation status bar. Ctrl/Cmd/Shift click adds to selection; groups select and move together. Deterministic operations cover six align modes, horizontal/vertical distribution, group/ungroup, front/back ordering, duplicate with regenerated IDs, delete, editor visibility, runtime visibility, and lock. Layers synchronize selection and expose hierarchy, lock, visibility, names and z-order. Undo/redo is snapshot-based, debounced, and bounded to 50 entries. Canvas resolution defaults to 1920×1080 and supports custom bounded dimensions; transform-aware pointer math preserves coordinates under zoom and pan. Preview is visibly marked **PREVIEW / NOT LIVE** and control widgets remain non-interactive there.

The generic original library retains tanks, pumps, valves, pipes, motors, conveyors, gauges, indicators, controls, trends, alarms and matrices and defines extensible primitives/categories for shapes, text, navigation, fans, compressors, chillers, heat exchangers, sensors and electrical equipment. It contains no vendor-copied graphics.

## Templates, bindings, and state

Symbol and Faceplate Templates have stable IDs, separate draft/published revision pointers and immutable SHA-256 revision payloads. A published screen stores `templateId` plus a pinned `templateRevision`; mutable template drafts therefore cannot mutate live screens. A Symbol exposes semantic roles, properties and quality-aware dynamic state. A Faceplate is Asset-centric and exposes values, commands, alarms, trend and Asset navigation. Instances store Asset + Template, not PLC addresses.

Bindings support either `tagId` or canonical C2/C5 `assetId + semanticRole`. SemanticRole stays an extensible string. The validator resolves the latter against current canonical Tags, so rebinding `P-101/RunStatus` from one concrete Tag to another requires no screen edit. Dynamic configuration is declarative (`visibility`, fill/state/text/rotation/opacity, formatting and state maps); arbitrary JavaScript is not accepted. State maps must define honest Unknown/Bad behavior.

Examples:

* **Pump Symbol:** roles `RunStatus`, `Fault`, `Speed`; states Stopped/Running/Faulted/Unknown; instance binds Asset P-101.
* **Pump Faceplate:** roles `RunStatus`, `Speed`, `Current`, `Temperature`, `StartCommand`, `StopCommand`, `Setpoint`; commands resolve canonical writable Tags and use existing SBO endpoints.
* **Tank/Level:** Tank bound to Asset TK-101 + `Level`, with explicit Bad/Unknown color; a direct Tag gauge remains supported.
* **Rollback:** choose published revision 3; rollback creates revision 7 from its payload and publishes 7 rather than deleting revisions 4–6.

## Validation, packages, and security

The backend path checks screen name/resolution, JSON depth/size, unique IDs, finite positive geometry, direct Tag and Asset/SemanticRole bindings, unsafe SVG, and unsafe navigation. Publish cannot bypass it. Validation results contain candidate revision and structured error/warning/object details for the publish review.

Export uses `EdgeGateway.Scada`, format version 1, schema compatibility `C6`, timestamp, stable IDs, screen/revision and template data. Import is bounded, supports dry-run, rejects future/incompatible packages and ID collisions, reports conflicts and never imports executable scripts. SVG script/event handlers and `javascript:` navigation are rejected.

Viewer/Operator can read published runtime according to current permissions; Supervisor can read/edit/validate engineering state; Admin publishes, rolls back, imports and publishes templates. These are native ASP.NET Core policies and the visualization Module owns all registrations/endpoints. Widgets never address adapters or protocols. Direct controls and Faceplate commands continue through authenticated `/select` then `/write`, preserving writable checks, SBO, HA fencing, interlocks and audit.

## Known limitations

Smart guides are grid/edge aids rather than CAD constraints; groups use shared logical movement without proportional child scaling; package import rejects conflicts rather than offering interactive merge; browser E2E and Docker-backed industrial recovery remain PR CI qualification. Operator kiosk/multi-monitor redesign is intentionally C7, not C6.
