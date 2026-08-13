import { LEGACY_ROUTE_ALIASES, PRODUCT_ROUTES } from "../src/navigation/productNavigation";

export const canonicalRoutes = [
  "/login",
  ...PRODUCT_ROUTES.map((route) => route.path === "/app/tags/:id" ? "/app/tags/stability-temperature" : route.path),
] as const;

export const legacyRoutes = [
  ...LEGACY_ROUTE_ALIASES.map(([source, target]) => [`/app/${source}`, target] as const),
  ["/app/org-chart", "/app/system/users/org-chart"] as const,
  ["/app/operations/overview", "/app"] as const,
  ["/dashboard/alarms", "/app/operations/alarms"] as const,
];
