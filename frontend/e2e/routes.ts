import { LEGACY_ROUTE_ALIASES, PRODUCT_NAVIGATION } from "../src/navigation/productNavigation";

export const canonicalRoutes = [
  "/login",
  ...PRODUCT_NAVIGATION.flatMap((group) => group.items.map((item) => item.to)),
  "/app/tags/stability-temperature",
  "/app/engineering/visualization/process-screens",
  "/app/engineering/visualization/dashboards",
  "/app/system/users/org-chart",
] as const;

export const legacyRoutes = [
  ...LEGACY_ROUTE_ALIASES.map(([source, target]) => [`/app/${source}`, target] as const),
  ["/app/org-chart", "/app/system/users/org-chart"] as const,
  ["/app/operations/overview", "/app"] as const,
  ["/dashboard/alarms", "/app/operations/alarms"] as const,
];
