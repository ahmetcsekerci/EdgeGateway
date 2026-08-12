# Standalone SCADA UX hardening

This work is intentionally outside the Product Convergence phase sequence.

## Audit findings

The Engineering Studio rendered four fixed side columns at once (palette, templates, inspector, and layers), exposed alignment/arrangement commands as unexplained abbreviations, and allowed the canvas to become a narrow remainder. Canvas settings and Layers competed for permanent space. Preview identification was understated. The operator runtime supported browser fullscreen but had no in-application focus mode.

## Changes

- Consolidated Process Controls into a **Library / Symbols & Faceplates** left dock and Canvas/Inspector with Layers into one right tabbed dock. Both docks can be hidden independently; choosing the relevant tab hides the other tool.
- Added persisted, validated workspace preferences, a one-click default reset, clamped dock sizing data, and canvas-protecting responsive fallbacks. The right dock yields below 1440 px and both docks yield below 1100 px.
- Added Engineering Focus Mode. It hides both docks and restores their prior state on exit.
- Replaced abbreviation buttons with keyboard-accessible Align, Distribute, Arrange, and Group command menus. Icon controls have accessible names and visible focus.
- Gave the canvas an explicit design extent and compact Zoom out/current zoom/Zoom in/Fit/Reset controls. Fit derives an aspect-preserving scale from the current workspace, so it reacts after dock or viewport changes without altering canvas coordinates.
- Strengthened DESIGN versus PREVIEW / NOT LIVE status treatment.
- Added Runtime Focus independently from browser fullscreen. It overlays application chrome while retaining the runtime toolbar and an obvious exit; Escape closes preferences/focus.

Existing published-only runtime resolution, telemetry, alarm, historian, binding, lifecycle, and safe-control behavior were not changed.

## Validation

Baseline: .NET Release build and all 315 backend tests passed; frontend lint and TypeScript passed with existing warnings; all 31 Vitest tests and the production build passed.

Final qualification runs the same complete backend/frontend gates. Workspace preference tests cover invalid persistence, restoration, clamping, and responsive canvas protection. Existing runtime tests continue to cover published snapshot resolution and aspect-ratio fitting.

No Chromium/Chrome binary was available in the task environment, so browser screenshots and live multi-resolution visual inspection were unavailable. CSS breakpoints, TypeScript, component tests, and production rendering were used instead.

## Non-blocking limitations

Dock widths are validated and represented in preferences but this iteration does not add pointer-drag resize handles; the compact tabbed/collapsible design is the primary sizing mechanism. Inspector property-section taxonomy remains the existing domain-oriented grouping and can be refined later without changing the workspace shell.

## Definition-of-Done audit

The follow-up audit checked every mandatory gate against implementation and qualification evidence:

| Mandatory requirement | Result | Evidence |
| --- | --- | --- |
| Canvas dominant; closing docks expands it; minimum width protected | PASS | Flexible center, independently conditional docks, 560 px desktop floor, and responsive dock-yield rules. |
| Library, Templates, Inspector/Canvas Settings, and Layers can be hidden | PASS | Library/Templates and Inspector/Layers use one tabbed dock per side; either dock can be independently closed. |
| Focus Mode increases space and restores panel state | PASS | Both docks are removed while focused and the pre-focus preference snapshot is restored on exit. |
| Panel persistence is safe and resettable | PASS | Local preferences validate visibility/tabs and clamp widths; reset returns safe defaults. |
| Toolbar is discoverable and responsive | PASS | Abbreviations were replaced with named Align/Distribute/Arrange/Group menus; the toolbar wraps rather than overflowing. |
| Zoom, pan, drag/drop coordinates, grid/snap, and Fit remain correct | PASS | Coordinate transforms remain zoom/pan aware; Fit reads the live canvas viewport and preserves aspect ratio; existing coordinate paths are unchanged. |
| Design, Preview, and published Runtime are distinct | PASS | Persistent DESIGN or PREVIEW / NOT LIVE treatment; Runtime remains a separate published-only route without engineering controls. |
| Runtime maximizes process area and has practical focus/fullscreen | PASS | Aspect-preserving runtime canvas, auto-hiding operator toolbar, Runtime Focus overlay, browser fullscreen, and clear exit controls. |
| Alarm banner remains visible and non-blocking | PASS | Alarm height is reserved in normal/focus/fullscreen runtime, banner stays above overlays, and acknowledgement/audio/console actions remain available. |
| Faceplates remain bounded and usable | PASS | Template instances have registered renderers; Faceplates open in a viewport-bounded, internally scrolling dialog with close, backdrop, and Escape behavior. |
| Trend/alarm widgets avoid overflow regressions | PASS | Existing bounded widget shells, responsive chart container, truncated/scrollable labels, and loading/error/empty states remain intact. |
| 1366/1440/1680/1920/2560 strategy | PASS | At 1366 the right dock yields; from 1440 both compact docks can coexist; wider sizes grow the canvas; extreme widths yield both docks. |
| Keyboard/accessibility basics | PASS | Accessible icon names, tab semantics, visible focus, keyboard-native menus, and Escape dismissal are present. |
| SCADA domain behavior unchanged | PASS | Published snapshots, lifecycle, telemetry, bindings, alarms, historian, SBO/control, and safety paths were not altered. |
| Frontend and backend qualification; diff hygiene | PASS | Complete frontend pipeline, 315-test backend suite, production build, and `git diff --check` pass. |

All original mandatory Definition-of-Done requirements are satisfied. Pointer-drag dock resizing and browser screenshot validation remain non-mandatory limitations under the task's allowed tabbed/collapsible pattern and no-browser fallback.
