import type { RbacRole } from "@/auth/AuthContext";

export type NavigationIcon =
  | "overview" | "process" | "alarms" | "trends" | "connectivity"
  | "tags" | "visualization" | "workOrders" | "oee" | "reports"
  | "dashboard" | "advisory" | "gateway" | "diagnostics" | "assets" | "migration";

export interface ProductNavigationItem {
  label: string;
  to: string;
  icon: NavigationIcon;
  minRole: RbacRole;
  end?: boolean;
}

export type RouteVisibility = "menu" | "contextual";
export interface ProductRouteMetadata {
  path: string;
  group: string;
  title: string;
  minRole: RbacRole;
  visibility: RouteVisibility;
}

export interface ProductNavigationGroup {
  label: "Operations" | "Engineering" | "Maintenance" | "Analytics" | "System";
  items: ProductNavigationItem[];
}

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
      { label: "Migration Studio", to: "/app/engineering/migrations", icon: "migration", minRole: "supervisor" },
      { label: "Commissioning", to: "/app/engineering/commissioning", icon: "migration", minRole: "supervisor" },
      { label: "Cutover", to: "/app/engineering/cutover", icon: "migration", minRole: "supervisor" },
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
      { label: "Reliability", to: "/app/analytics/reliability", icon: "diagnostics", minRole: "viewer" },
      { label: "Management Dashboards", to: "/dashboard", icon: "dashboard", minRole: "viewer" },
      { label: "Reports", to: "/app/analytics/reports", icon: "reports", minRole: "supervisor" },
      { label: "Operations Advisor", to: "/app/analytics/operations-advisor", icon: "advisory", minRole: "supervisor" },
      { label: "Advisory Analytics", to: "/app/analytics/advisory", icon: "advisory", minRole: "supervisor" },
    ],
  },
  {
    label: "System",
    items: [
      { label: "Gateway & Data", to: "/app/system/gateway", icon: "gateway", minRole: "supervisor" },
      { label: "Diagnostics", to: "/app/system/diagnostics", icon: "diagnostics", minRole: "supervisor" },
      { label: "Field Readiness", to: "/app/system/field-readiness", icon: "diagnostics", minRole: "admin" },
      { label: "Config Deployment", to: "/app/system/config-deployment", icon: "migration", minRole: "admin" },
      { label: "Recovery", to: "/app/system/recovery", icon: "gateway", minRole: "admin" },
      { label: "Recovery Audit", to: "/app/system/recovery-audit", icon: "diagnostics", minRole: "admin" },
      { label: "Support Bundle", to: "/app/system/support-bundle", icon: "diagnostics", minRole: "admin" },
    ],
  },
];

export const PAGE_TITLES: Record<string, { group: string; title: string }> = Object.fromEntries(
  PRODUCT_NAVIGATION.flatMap((group) => group.items.map((item) => [item.to, { group: group.label, title: item.label }])),
);

export const CONTEXTUAL_ROUTES: readonly ProductRouteMetadata[] = [
  { path: "/app/tags/:id", group: "Engineering", title: "Tag Details", minRole: "viewer", visibility: "contextual" },
  { path: "/app/engineering/visualization/process-screens", group: "Engineering", title: "Process Screen Designer", minRole: "admin", visibility: "contextual" },
  { path: "/app/engineering/visualization/dashboards", group: "Engineering", title: "Dashboard Designer", minRole: "admin", visibility: "contextual" },
  { path: "/app/system/users/org-chart", group: "System", title: "User Organization", minRole: "admin", visibility: "contextual" },
] as const;

export const PRODUCT_ROUTES: readonly ProductRouteMetadata[] = [
  ...PRODUCT_NAVIGATION.flatMap((group) => group.items.map((item) => ({
    path: item.to, group: group.label, title: item.label, minRole: item.minRole, visibility: "menu" as const,
  }))),
  ...CONTEXTUAL_ROUTES,
];

export function routeMetadata(pathname: string): ProductRouteMetadata | undefined {
  return PRODUCT_ROUTES.find((route) => route.path === pathname ||
    (route.path.endsWith(":id") && pathname.startsWith(route.path.slice(0, -3))));
}

export function browserTitle(pathname: string): string {
  if (pathname === "/login") return "Sign in | EdgeGateway";
  const route = routeMetadata(pathname);
  return `${route?.title ?? "Workspace"} | EdgeGateway`;
}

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
  ["reliability", "/app/analytics/reliability"],
  ["reports", "/app/analytics/reports"],
  ["operations-advisor", "/app/analytics/operations-advisor"],
  ["ai", "/app/analytics/advisory"],
  ["settings", "/app/system/gateway"],
  ["settings/diagnostics", "/app/system/diagnostics"],
  ["config-deployment", "/app/system/config-deployment"],
  ["recovery", "/app/system/recovery"],
  ["recovery-audit", "/app/system/recovery-audit"],
  ["support-bundle", "/app/system/support-bundle"],
];

export function visibleNavigation(role: RbacRole): ProductNavigationGroup[] {
  const levels: Record<RbacRole, number> = { viewer: 0, operator: 100, supervisor: 200, admin: 300 };
  return PRODUCT_NAVIGATION.map((group) => ({
    ...group,
    items: group.items.filter((item) => levels[role] >= levels[item.minRole]),
  })).filter((group) => group.items.length > 0);
}
