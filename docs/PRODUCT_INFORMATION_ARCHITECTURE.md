# Product Information Architecture

Status: C1 local baseline (2026-08-12)

## Principles

EdgeGateway navigation follows user jobs rather than implementation modules. Only working destinations are shown. Menu visibility uses the existing `viewer → operator → supervisor → admin` hierarchy for usability; ASP.NET Core authorization remains authoritative.

## Navigation hierarchy

| Group | Working destinations | Minimum role |
|---|---|---|
| Operations | Overview, Process, Alarms, Trends | Viewer |
| Engineering | Devices & Connectivity, Tags | Supervisor |
| Engineering | Visualization (Process Screens and Management Dashboard designers) | Admin |
| Maintenance | Work Orders | Operator |
| Analytics | OEE & Downtime, Management Dashboards | Viewer |
| Analytics | Reports, Advisory Analytics | Supervisor |
| System | Gateway & Data, Diagnostics | Supervisor |

Incident, Asset Model, Equipment, Reliability, certificates, deployments, fleet, and audit destinations are omitted because their complete runtime workflows do not exist yet. The organizational user hierarchy is not an industrial asset hierarchy and is therefore removed from primary navigation; the existing page remains available to administrators at `/app/system/users/org-chart`.

## Persona intent

- **Plant Operator / Viewer:** begins at Operational Overview and reaches live Process, Alarms, Trends, and configured OEE without entering engineering menus.
- **Maintenance Technician / Operator:** additionally sees Work Orders and a maintenance workspace. Tag trends remain the honest equipment-diagnostic bridge until C2 introduces canonical assets.
- **Commissioning / Controls Engineer / Supervisor:** additionally sees Devices & Connectivity, Tags, reports, advisory analytics, gateway/data settings, and diagnostics.
- **Plant Manager:** uses the Management workspace, OEE & Downtime, and Management Dashboards. Reports appear when the account has Supervisor access because that matches the current route policy.
- **OT / System Administrator:** sees every group and the existing visualization designers. User management remains inside Gateway & Data settings; the organization hierarchy is reachable there by direct administrative route.

## Canonical routes and aliases

Canonical paths use job-oriented namespaces: `/app/operations/*`, `/app/engineering/*`, `/app/maintenance/*`, `/app/analytics/*`, and `/app/system/*`. `/app` is the Operational Overview workspace.

Saved bookmarks remain valid through one-way redirects:

| Legacy route | Canonical destination |
|---|---|
| `/app/scada/runtime` | `/app/operations/process` |
| `/app/live` | `/app/operations/trends` |
| `/app/alarms` | `/app/operations/alarms` |
| `/app/adapters` | `/app/engineering/connectivity` |
| `/app/tags` | `/app/engineering/tags` |
| `/app/scada/designer` | `/app/engineering/visualization/process-screens` |
| `/app/dashboard/designer` | `/app/engineering/visualization/dashboards` |
| `/app/dashboard/runtime` | `/dashboard` |
| `/app/maintenance` | `/app/maintenance/work-orders` |
| `/app/oee` | `/app/analytics/oee` |
| `/app/settings` | `/app/system/gateway` |

The alias table is centralized with the navigation model to prevent divergent labels and redirect loops. A future Playwright suite should exercise rendered navigation, browser history, narrow viewports, and all aliases end to end; C1 does not add a large frontend test framework solely for routing.
