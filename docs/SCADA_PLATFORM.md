# EdgeGateway — SCADA & Executive HMI Platform

Implementation notes for the multi-canvas SCADA/HMI layer built on top of the
IIoT gateway. Everything below was verified running against the live `opc-plc`
simulator in Docker.

---

## 1. What was built, and where

| Phase | Area | Key files |
|---|---|---|
| 1 | Schema + entities | `SqliteMigrator.cs` (4 new tables), `Core/Models/ScadaModels.cs` |
| 1 | Repositories | `SqliteScadaLayoutRepository.cs`, `SqliteScadaAlarmRepository.cs`, `SqliteSmtpSettingsRepository.cs` |
| 1 | REST API | `Host/Scada/ScadaEndpoints.cs` |
| 2 | Alarm engine | `Host/Scada/AlarmEvaluatorService.cs` |
| 2 | SMTP | `Host/Scada/SmtpNotificationService.cs`, `SecretProtector.cs` |
| 2b | Alarm UI | `components/AlarmBanner.tsx`, `pages/ScadaAlarmConsole.tsx` |
| 3 | Designer | `components/designer/{Canvas,Palette,Inspector}.tsx`, `pages/ScadaDesigner.tsx` |
| 3 | Widgets | `components/scada-widgets/{ProcessWidgets,ExecutiveWidgets,registry,types}.tsx` |
| 4 | Live binding | `telemetry/TelemetryStore.ts`, `telemetry/useTelemetry.ts` |
| 5 | History | `Host/Scada/Lttb.cs`, `HistoryQueryService.cs` |

### API surface

```
GET    /api/layouts?type=            POST /api/layouts        PUT /api/layouts/{id}
GET    /api/layouts/{id}             POST /api/layouts/{id}/default
GET    /api/layouts/default/{type}   DELETE /api/layouts/{id}

GET    /api/alarm-rules              POST /api/alarm-rules    DELETE /api/alarm-rules/{id}
GET    /api/alarm-events/active      GET  /api/alarm-events/history
GET    /api/alarm-events/summary     POST /api/alarm-events/{id}/ack
POST   /api/alarm-events/ack-all

GET    /api/smtp                     PUT  /api/smtp           POST /api/smtp/test

GET    /api/history/trend?tagIds=a,b&from=&to=&maxPoints=
```

---

## 2. Design decisions worth knowing

**The old alarm engine was replaced, not duplicated.** The pre-existing
`AlarmEngine` (`AlarmRules`/`AlarmInstances`, 3-state) does not support
HighHigh/Low/LowLow, deadband, or the 4-state Ack lifecycle. Rather than run two
evaluators over every tag value, the new `AlarmEvaluatorService` owns SCADA
alarms. The legacy engine still runs for the existing `/api/alarms/*` endpoints
used by the Executive dashboard — **see “Remaining work” for removing it.**

**Widget updates bypass React state.** SignalR delivers ~4 batches/sec. Writing
those into a context would re-render every widget on the canvas each tick.
Instead `TelemetryStore` holds values in a `Map` and widgets subscribe per-tag
via `useTagValue(tagId)` — only widgets bound to a changed tag re-render.
`subscribeAll` exists for the Live page but should be used sparingly.

**Free-form canvas, not a grid library.** No `react-grid-layout` dependency:
P&ID screens need arbitrary positioning, and adding a dependency risked the
peer-dep problem that already broke the Docker build once. Drag/resize/snap are
~200 lines of pointer handling in `Canvas.tsx`.

**One SignalR connection.** `AppLayout` owns the bridge; `LivePage` and all
widgets read from the shared store. Previously each page opened its own hub
connection.

**`layout_json` is opaque to the backend.** The server stores and returns the
widget array verbatim, so the widget schema can evolve on the frontend without
a migration. `parseLayout()` tolerates both the current `{widgets, canvas}`
shape and a bare legacy array.

**SMTP passwords are encrypted at rest** (AES-GCM, key derived via PBKDF2 from
`EDGE_SECRET_KEY` or `Jwt__Secret`) and never returned by the API — `GET /api/smtp`
reports only `hasPassword`. Verified: the DB column contains `aesgcm:…` and no
plaintext.

---

## 3. Verified behaviour

Against live `opc-plc` telemetry:

| Check | Result |
|---|---|
| Create SCADA screen + Executive dashboard | both saved, switch cleanly, `is_default` enforced per type |
| Tank bound to `ns=3;s=FastUInt1`, Runtime mode | fluid height sampled 24.8 → 25.1 over 6 s — live |
| Inspector live preview | shows the bound tag's value + Good-quality dot while editing |
| Alarm rule High @ 50 on FastUInt1 | fired once at 684, `ActiveUnack`, Critical |
| Duplicate suppression | 1 event after 12 s of 500 ms updates (not 24) |
| Acknowledge | `ActiveUnack → ActiveAck`, unacked 1→0, banner cleared |
| Alarm banner | red, blinking, audio toggle, ACK ALL, auto-hides when acked |
| SMTP save → restart → test | password decrypts, real connection attempted, fails gracefully |
| LTTB downsampling | 974 raw → 200 points; 82 raw → 10/25 at lower caps |
| `docker compose restart edge-gateway` | layouts + bindings + rules + acked event + 964 history rows all intact, **no duplicate alarm re-fired** |
| Unknown `/api/*` route | 404 JSON (previously 200 + HTML, see below) |

### Two bugs found by running it

- **`MapFallbackToFile` swallowed unmatched API routes**, returning `200` + the
  SPA's `index.html` for any unknown `GET /api/...`. This masked real 404s and
  made an endpoint smoke test pass against a container that didn't have the
  endpoints. Now `/api`, `/hubs`, `/metrics`, `/health`, `/ready` return JSON 404.
- **Empty-string config was treated as configured.** `Jwt__Secret=${JWT_SECRET:-}`
  in compose yields `""`, which is not `null`, so `?? default` never fired and
  `SymmetricSecurityKey` got a zero-length key — every request 500'd. All JWT
  config reads now use `IsNullOrWhiteSpace`.

---

## 4. Remaining work

### Functional gaps

- **Toggle/Switch widget is read-only.** There is no OPC UA *write* path in the
  gateway, so an operator clicking a switch cannot command the PLC. The widget
  renders live state correctly but is a display, not a control. Implementing
  supervisory control needs `Session.WriteAsync` on `OpcUaAdapter`, a
  `POST /api/tags/{id}/write` endpoint, and an audit trail — deliberately out of
  scope here because unaudited write access to a PLC is a safety issue.
- **Legacy alarm engine still runs.** `AlarmEngine` evaluates every tag value in
  parallel with the SCADA engine. Once `ExecutiveDashboard`/`AlarmCenter` are
  repointed at `/api/alarm-events/*`, delete `AlarmEngine`, `IAlarmEngine`,
  `AlarmRules`/`AlarmInstances` and the `/api/alarms/*` group.
- **No per-user attribution.** Acknowledgements record `"operator"`; there is no
  login UI, so the acking user is not identified. Ties into the outstanding
  auth item in `PRODUCTION_READINESS.md`.
- **Alarm delay/on-duration is not implemented.** The spec's deadband is
  implemented; a "must persist N seconds before firing" delay is not.
- **Canvas background image** is stored in the model and rendered, but there is
  no upload UI — it expects a URL.

### Scaling / performance

- Trend queries read up to 200k raw rows before downsampling. For 30-day ranges
  over dense tags, add SQL-side time-bucket pre-aggregation (or a rollup table)
  before LTTB.
- `alarm_events` grows unbounded — the retention/purge engine covers
  `SensorData` only. Add an alarm-history retention policy.
- The SPA bundle is now 871 kB (268 kB gzipped). Route-level `React.lazy` on the
  designer would meaningfully cut first paint on a Pi.

### Testing

Still no automated tests. Highest-value targets for this layer:
`Lttb.Downsample` (pure function, easy to property-test), the alarm state
machine in `AlarmEvaluatorService` (deadband + transition table), and
`parseLayout` round-tripping.
