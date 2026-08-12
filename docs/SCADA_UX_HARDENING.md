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
