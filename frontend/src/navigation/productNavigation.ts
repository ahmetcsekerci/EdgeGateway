import type { RbacRole } from "@/auth/AuthContext";

export type NavigationIcon =
  | "overview" | "process" | "alarms" | "trends" | "connectivity"
  | "tags" | "visualization" | "workOrders" | "oee" | "reports"
  | "dashboard" | "advisory" | "gateway" | "diagnostics" | "assets";

export interface ProductNavigationItem {
  label: string;
  to: string;
  icon: NavigationIcon;
  minRole: RbacRole;
  end?: boolean;
}

export interface ProductNavigationGroup {
  label: "Operations" | "Engineering" | "Maintenance" | "Analytics" | "System";
  items: ProductNavigationItem[];
}

/**
 * C1 product navigation. Entries represent working destinations only. Role checks
 * improve discoverability; backend authorization remains the security boundary.
 */
export const PRODUCT_NAVIGATION: ProductNavigationGroup[] = [
  {
    label: "Operations",
    items: [
      { label: "Overview", to: "/app", icon: "overview", minRole: "viewer", end: true },
      { label: "Process", to: "/app/operations/process", icon: "process", minRole: "viewer" },
      { label: "Alarms", to: "/app/operations/alarms", icon: "alarms", minRole: "viewer" },
      { label: "Trends", to: "/app/operations/trends", icon: "trends", minRole: "viewer" },
    ],
  },
  {
    label: "Engineering",
    items: [
      { label: "Devices & Connectivity", to: "/app/engineering/connectivity", icon: "connectivity", minRole: "supervisor" },
      { label: "Data Routes", to: "/app/engineering/data-routes", icon: "connectivity", minRole: "supervisor" },
      { label: "Asset Model", to: "/app/engineering/assets", icon: "assets", minRole: "supervisor" },
      { label: "Tags", to: "/app/engineering/tags", icon: "tags", minRole: "supervisor" },
      { label: "Visualization", to: "/app/engineering/visualization", icon: "visualization", minRole: "admin" },
    ],
  },
  {
    label: "Maintenance",
    items: [
      { label: "Work Orders", to: "/app/maintenance/work-orders", icon: "workOrders", minRole: "operator" },
    ],
  },
  {
    label: "Analytics",
    items: [
      { label: "OEE & Downtime", to: "/app/analytics/oee", icon: "oee", minRole: "viewer" },
      { label: "Management Dashboards", to: "/dashboard", icon: "dashboard", minRole: "viewer" },
      { label: "Reports", to: "/app/analytics/reports", icon: "reports", minRole: "supervisor" },
      { label: "Advisory Analytics", to: "/app/analytics/advisory", icon: "advisory", minRole: "supervisor" },
    ],
  },
  {
    label: "System",
    items: [
      { label: "Gateway & Data", to: "/app/system/gateway", icon: "gateway", minRole: "supervisor" },
      { label: "Diagnostics", to: "/app/system/diagnostics", icon: "diagnostics", minRole: "supervisor" },
    ],
  },
];

export const PAGE_TITLES: Record<string, { group: string; title: string }> = Object.fromEntries(
  PRODUCT_NAVIGATION.flatMap((group) => group.items.map((item) => [item.to, { group: group.label, title: item.label }])),
);

export const LEGACY_ROUTE_ALIASES: ReadonlyArray<readonly [string, string]> = [
  ["overview", "/app"],
  ["live", "/app/operations/trends"],
  ["alarms", "/app/operations/alarms"],
  ["scada", "/app/operations/process"],
  ["scada/runtime", "/app/operations/process"],
  ["dashboard/runtime", "/dashboard"],
  ["tags", "/app/engineering/tags"],
  ["adapters", "/app/engineering/connectivity"],
  ["scada/designer", "/app/engineering/visualization/process-screens"],
  ["dashboard/designer", "/app/engineering/visualization/dashboards"],
  ["maintenance", "/app/maintenance/work-orders"],
  ["oee", "/app/analytics/oee"],
  ["reports", "/app/analytics/reports"],
  ["ai", "/app/analytics/advisory"],
  ["settings", "/app/system/gateway"],
  ["settings/diagnostics", "/app/system/diagnostics"],
];

export function visibleNavigation(role: RbacRole): ProductNavigationGroup[] {
  const levels: Record<RbacRole, number> = { viewer: 0, operator: 100, supervisor: 200, admin: 300 };
  return PRODUCT_NAVIGATION.map((group) => ({
    ...group,
    items: group.items.filter((item) => levels[role] >= levels[item.minRole]),
  })).filter((group) => group.items.length > 0);
}
