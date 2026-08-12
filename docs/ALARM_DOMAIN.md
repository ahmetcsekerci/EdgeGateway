# Canonical Alarm Domain (C8)

## Canonical ownership

C8 designates the existing `alarm_rules` / `alarm_events` persistence and `ScadaAlarmRule` / `ScadaAlarmEvent` compatibility-named CLR records as the **single canonical alarm definition and occurrence domain**. The names remain to avoid breaking serialized C7 documents; they do not denote a separate SCADA engine. `AlarmEvaluatorService`, owned by the C3 `alarms` module, is the only runtime evaluator. `AlarmEngine` and its escalation worker are no longer registered or invoked. The old `AlarmRules` / `AlarmInstances` tables are import-only compatibility sources.

The canonical API is `/api/alarms`: `definitions`, `active`, `history`, `summary`, occurrence `acknowledge`, `shelve`/`unshelve`, and definition `suppress`/`unsuppress`. C7 `/api/alarm-rules` and `/api/alarm-events` routes are adapters over exactly the same repository, evaluator, lifecycle and tables. The Operations alarm console, SCADA alarm widgets, Asset correlation, OEE and reporting all read `alarm_events`; the former executive alarm route redirects to the Operations console.

## Definition, binding, conditions, and severity

A definition has stable ID, Tag binding, name, severity, alarm type, threshold, deadband, enabled state, notification/work-order policy, on/off delays, suppression state, timestamps and C8 metadata columns for description, Asset/SemanticRole, priority, message, acknowledgement/latching policy, configuration version and archive state. Direct `TagId` is the evaluated binding. Asset and SemanticRole are canonical C2/C5 context and never PLC, adapter or Connection addresses. Definitions may omit TagId and bind by AssetId + SemanticRole; each rule reload resolves the current enabled canonical C2/C5 Tag, so a concrete Tag rebind needs no definition rewrite. Direct TagId remains supported.

Supported conditions remain HighHigh, High, Low, LowLow and DigitalMatch. High conditions activate at or above their threshold and return at or below `threshold - deadband`; Low activates at or below its threshold and is symmetric at `threshold + deadband`. DigitalMatch uses the established tolerance. A two-sample debounce and configured `DelayOnSeconds`/`DelayOffSeconds` prevent chatter. Severity is one deterministic vocabulary: Info, Warning, Critical; repository ordering puts Critical first, then Warning, then Info and newest occurrences.

## Quality and evaluation ownership

Only `Quality.Good` telemetry is evaluated. Bad, Uncertain, stale or unavailable telemetry neither raises nor clears a process alarm from an old value. A dedicated communication alarm must be engineered if loss of communication itself should alarm. Ingestion is leader-gated before telemetry persistence or alarm evaluation, and calls only the canonical evaluator, preventing dual-node and dual-engine creation.

## Occurrence lifecycle

Process condition and acknowledgement are separate:

* Normal -> ActiveUnack on a qualified first edge.
* ActiveUnack -> ActiveAck when acknowledged; acknowledgement never clears the process condition.
* ActiveUnack -> ClearedUnack when the process returns before acknowledgement.
* ActiveAck -> ClearedAck when the process returns.
* ClearedUnack -> ClearedAck when acknowledged after return.
* ClearedAck is complete and the definition is rearmed.

A returned-but-unacknowledged occurrence remains visible and keeps its stable ID. Re-evaluation and restart recover all ActiveUnack, ActiveAck and ClearedUnack rows. A continuous/reappearing condition in the same unacknowledged lifecycle increments occurrence count rather than creating duplicate rows or notifications. Each first edge snapshots rule name, severity, condition, trigger/threshold values and activation time; C8 schema also reserves message, unit, quality, Asset and SemanticRole snapshots so later definition edits cannot rewrite historical meaning. Current behavior is non-latched by default; acknowledgement-required returned occurrences provide the established latch-like attention semantics.

## Acknowledgement, shelving, and suppression

Acknowledgement accepts only a persisted occurrence, uses conditional state transitions, records UTC time and the authenticated JWT actor, and is idempotent. Concurrent requests converge on the persisted state; acknowledgement never changes the measured process condition. Operator authorization applies to acknowledgement.

Shelving is occurrence-scoped, temporary and bounded by endpoint validation. It records actor, reason, shelving time and expiry. It does not delete history or disable evaluation. Manual unshelve and automatic expiry restore visibility; expiry is checked on the background lifecycle pass and survives restart because shelf data is persisted.

Suppression is definition-scoped and prevents new occurrence generation during an explicit bounded engineering/maintenance window. It records actor, source, suppression time, reason and expiry and remains visible on the definition. Unsuppression is explicit or automatic at expiry. Disabled means the definition is absent from evaluator cache; shelved means an existing occurrence is temporarily deferred; suppressed means an enabled definition intentionally prevents generation. These states never alias one another.

## History, live updates, notifications, and consumers

`alarm_events` is alarm-domain history (not C9 Historian storage). Active and history queries are indexed by state/rule/tag/time. Occurrence rows retain activation, return, acknowledgement, actor, shelving and occurrence count. Summary is computed server-side from canonical rows. SignalR publishes `AlarmEvent` after persisted transitions; clients first load a REST snapshot and periodically reconcile, so reconnect or missed deltas recover current truth.

Email and automatic work-order side effects occur only on the canonical first activation edge. Duplicate loops, reactivation inside one open lifecycle, shelved occurrences and suppressed definitions do not send duplicate first-edge notifications. The HA replication barrier is crossed before SMTP. The legacy `AlarmEscalationService` is inactive because it targeted `AlarmInstances`; no second escalation writer remains.

Viewer may read; Operator may acknowledge; Supervisor/Admin policies govern shelving and engineering mutations under the existing ASP.NET Core route policy. Actor fields are taken from the authenticated principal, never trusted request-body identity.

## Additive migration and safety

Every startup idempotently imports `AlarmRule` rows as `legacy-alarmrule-{Id}` definitions and `AlarmInstance` rows as canonical occurrences. Operator, threshold, hysteresis, delay, severity, description/message, lifecycle timestamps and acknowledgement actor are mapped deterministically. Provenance (`legacy_source`, `legacy_source_id`) has unique indexes, so repeated startup cannot duplicate data. Existing `ScadaAlarmRule` / `ScadaAlarmEvent` rows already occupy the canonical tables and remain unchanged. Tags, Asset/SemanticRole assignments and all unrelated C0-C7 data remain additive and intact. Old tables are retained only as read/migration compatibility and have no registered evaluator or mutation API.

Deletion remains dependency-sensitive: definitions with occurrence history should be disabled/archived. The compatibility delete endpoint is retained for C7 clients; operators should use archive/disable for definitions with history.

## Known limitations

C8 does not add arbitrary expression alarms, a notification-platform redesign, historian redesign, incident workflows, or HA expansion. Delay timer start instants are in-memory and conservatively restart after a process restart; persisted active lifecycle, acknowledgement, shelf and suppression state is recovered. The compatibility CLR names will be renamed only in a separately versioned contract migration because changing them in C8 would break C7 serialized clients.
