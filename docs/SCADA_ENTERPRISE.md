# EdgeGateway — Enterprise SCADA Upgrade

Calculated tags, supervisory control with audit trail, decoupled kiosk runtime,
and separated Executive dashboard studio. Everything below was verified running
in Docker against the live `opc-plc` simulator.

---

## 1. Acceptance results

| # | Criterion | Result |
|---|---|---|
| 1 | `dotnet build` / `tsc -b` / `npm run build` | 0 errors, lint clean |
| 2 | `Calc_Power = ([FastUInt1] * 2.5) / 10` | live **382.25** vs expected **382.5**; history rows growing; **Critical alarm fired on the calculated tag** |
| 3 | Write + audit | SBO modal → OPC UA write → audit `#3 old=4567 → new=1234`; calculated-tag and read-only writes both **refused (403) and logged** |
| 4 | 3-screen carousel @ 5 s | rotated `2 → 0 → 1`, exactly one visible, **all 3 layers stayed mounted**, `everOffline: false`, telemetry kept flowing |
| 5 | `docker compose restart` | calculated tags, kiosk profiles, write logs, layouts, writable flags all intact; `Calc_Power` live again at 323.5 |

---

## 2. Key implementation decisions

**No NCalc — a hand-written evaluator.** NCalc resolves operators via runtime
reflection/`dynamic`, which does not survive the Native AOT publish this project
uses (`PublishAot=true`). `ExpressionEvaluator.cs` is a ~400-line recursive-descent
parser emitting only static code. Grammar covers `+ − * / % ^`, comparisons,
`&& ||`, parentheses, and 13 functions (`abs sqrt round floor ceil pow log min
max avg sum clamp if`). Tag references use `[TagId]`, so OPC UA NodeIds
containing `;` and `=` parse unambiguously.

**Calculated tags are first-class, not a UI concern.** `IngestionWorker` runs
every derived value through the *same* `HandleValueAsync` path as a physical
value — deadband filter → SignalR broadcast → alarm evaluation → SQLite batch.
That is why an alarm rule on `Calc_Power` fires exactly like one on a PLC tag.

**Cycle detection at load, not at evaluation.** `ReloadAsync` runs a three-colour
DFS over the dependency graph; cyclic tags are disabled with an error log rather
than being allowed to recurse at runtime. Chained calculated tags are supported
to a depth of 8.

**Writes are refused in three independent places.** Calculated tags and
read-only tags are rejected server-side (`TagWriteService`), the widget disables
itself client-side with a stated reason, and design mode passes
`interactive: false` so a designer can never issue a command by accident. Every
attempt — including both refusal paths — lands in `tag_write_logs`.

**OPC UA is strictly typed on write.** Writing a `double` to a `uint16` node
returns `BadTypeMismatch`. `WriteNodeAsync` reads the node's current value first
and converts to its CLR type before writing.

**Carousel keeps every screen mounted.** All layouts render simultaneously and
only `opacity` changes. Unmounting between slides would tear down each widget's
`useTagValue` subscription every rotation — the measured result is
`layersMounted: 3`, `everOffline: false` across a full cycle.

---

## 3. New surface

```
POST   /api/tags/{id}/write          { value, userId }   → 200 | 403
GET    /api/tags/write-logs?tagId=&limit=
POST   /api/tags/expression/test     { expression }      → live evaluation
POST   /api/tags/expression/validate { expression }      → syntax only
GET    /api/kiosk-configs?type=      POST /api/kiosk-configs
GET    /api/kiosk-configs/default/{type}   DELETE /api/kiosk-configs/{id}
```

Routes: `/app/scada/designer`, `/app/scada/runtime`,
`/app/dashboard/designer`, `/app/dashboard/runtime`.

Kiosk shortcuts: `F` / `F11` fullscreen, `Space` pause, `←` `→` manual slide.

---

## 4. Two defects found while verifying

- **`docker compose up -d --build` did not recreate the container.** The image
  rebuilt (new sha) but compose kept the old container running, so the API still
  answered without `isCalculated`/`expression`/`writable`. This silently
  invalidated a round of testing. `--force-recreate` is required after a schema
  change; worth remembering for deploys.
- **A tag created before the column migration stays non-calculated.** `Calc_Power`
  first created against the old schema kept `is_calculated = 0` and had to be
  updated via `PUT`. `POST /api/tags` correctly returns 409 for the duplicate,
  but there is no "convert existing tag to calculated" affordance in the UI.

---

## 5. Remaining work

### Security / correctness

- **Writes are unauthenticated.** `POST /api/tags/{id}/write` is not behind
  `JwtAuthMiddleware`, and `userId` is whatever the client sends — the UI always
  sends `"operator"`. For a real plant this must move under `/api/private/` with
  the acking user taken from the JWT subject, not the request body. This is the
  single most important item here: the audit trail currently records *that* a
  write happened, but cannot prove *who* did it.
- **No role separation.** Any user reaching the runtime page can command any
  writable tag. Citect/EcoStruxure gate this behind operator privilege levels.
- **`Writable` is set by the operator, not read from the server.** The OPC UA
  `AccessLevel` attribute is not consulted; a tag marked writable in the UI will
  still fail at the server if the PLC refuses, but it should be discovered and
  populated automatically during tag discovery.

### Functional gaps

- **Push button is not truly momentary** — it writes the configured value but
  never writes back the rest state. A real momentary output needs a timed
  reset or PLC-side one-shot.
- **Alarm on-delay** is still unimplemented (deadband is).
- **Calculated tags only recompute on source change.** A formula over a tag that
  stops updating holds its last value; there is no periodic re-evaluation or
  staleness timeout.
- **Kiosk profiles are global**, not per-display. Two plant-floor screens cannot
  show different rotations without separate browser profiles.

### Scaling

- `tag_write_logs` and `alarm_events` grow unbounded; retention covers only
  `SensorData`.
- Bundle is now 905 kB (276 kB gzipped). The designer, kiosk and executive
  studio should be `React.lazy` split — the kiosk display in particular loads
  the whole designer it never uses.
- Trend queries still read up to 200k raw rows before LTTB; needs SQL-side
  bucketing for multi-day ranges.

### Testing

Still no automated tests. `ExpressionEvaluator` is now the highest-value target —
it is pure, total, and security-relevant (it parses user input). The alarm state
machine and `Lttb.Downsample` follow.
