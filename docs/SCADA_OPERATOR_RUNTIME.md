# SCADA Operator Runtime (C7)

## Published configuration and entry

Operations → Process (`/app/operations/process`) is the operator entry. The runtime list contains only screens with a Published pointer, and the detail endpoint re-reads that exact immutable revision. Draft save/validation, template Draft editing, and failed publication cannot move the runtime pointer. Published instances retain their C6 pinned Symbol/Faceplate template revision. The deterministic start screen is the first Published process screen by name and stable ID; missing or unpublished screens produce a contained empty/not-found state.

Runtime endpoints are viewer-authorized: `GET /api/scada/runtime/screens`, `GET /api/scada/runtime/screens/{id}`, and the batched `GET /api/scada/runtime/screens/{id}/snapshot`. Engineering endpoints remain Supervisor/Admin-only and are never called by runtime widgets.

## Snapshot, live data, binding, and quality

Opening a screen collects all unique direct `TagId` and `AssetId + SemanticRole` bindings in one server operation. Semantic bindings resolve against current enabled canonical C5 Tags, so a later concrete Tag rebind needs no screen rewrite. Each response includes Published revision, binding resolution, value, normalized quality, timestamp, and effective per-Tag stale threshold. Missing and unresolved values remain unavailable; the runtime never fabricates zero.

The authenticated application-wide SignalR connection then applies coalesced live deltas. Automatic reconnect retains the visible last-known value and disables operator trust while disconnected. Store merging is timestamp-monotonic: an older REST response cannot replace a newer SignalR event. Widget subscriptions are Tag-scoped and cleanup functions remove listeners on navigation/Faceplate close; deterministic 100/500-listener tests cover dispatch and cleanup. Quality presentation distinguishes Good, Uncertain, Bad, Stale, and Unavailable. Disconnection and threshold expiry make retained values stale rather than healthy.

## Operator behavior

Runtime shares validated visual primitives but has no selection, resizing, Layers, grid, Draft, Validate, Publish, or template editor. Target canvas geometry is uniformly fit to the workstation viewport with aspect-ratio preservation and letterboxing. Fullscreen has a visible exit and keyboard shortcut. Unsupported/broken widgets are contained by the existing widget error boundary.

Existing alarm badges/console and Historian trend widgets remain the alarm and trend truth; C7 adds no competing alarm or historian model. Existing Faceplate instances remain Asset-centric, pinned to Published template revisions, resolve SemanticRole values, and use overlay context rather than raw PLC addresses. Nested Faceplates are not supported.

Controls continue through authenticated server-side `/select` then `/write`. Viewer sessions are read-only; Operator or elevated roles may request writes. The backend remains authoritative for writable state, SBO, interlocks, HA fencing, audit, rejection, timeout, and authorization. The confirmation UI prevents duplicate submission while pending and reports the returned result; commanded state is never substituted for later telemetry feedback. Loss of authentication or live connectivity removes control trust while visualization remains available.

## Revision and failure policy

A running screen is not hot-swapped. A newly Published revision is used on the next controlled screen load, preserving command confirmation context. Alarm or Historian request failures do not stop the global telemetry bridge; a malformed widget/document resolves to a contained empty/unknown visual. Published documents are parsed as bounded JSON and never executed as JavaScript, HTML, SVG handlers, or `javascript:` navigation.

Lightweight operator support context includes screen name/ID, publication timestamp/revision through the runtime response, connection state, last update, and stale count. Deep protocol diagnostics remain under System → Diagnostics.

## Known limitations

The existing alarm domain remains intentionally unconverged until C8, and Historian storage/advanced chart investigation remains C9. Browser-driven E2E and Docker-backed restart/protocol qualification remain external PR CI gates. The runtime does not claim phone editing, multi-monitor orchestration, or arbitrary script behaviors.
