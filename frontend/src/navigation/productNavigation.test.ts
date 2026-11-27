import { describe, expect, it } from "vitest";
import { browserTitle, CONTEXTUAL_ROUTES, PRODUCT_NAVIGATION, PRODUCT_ROUTES, routeMetadata, visibleNavigation } from "./productNavigation";

describe("product route metadata", () => {
  it("classifies every route as menu or contextual and keeps menu metadata canonical", () => {
    const menuPaths = PRODUCT_NAVIGATION.flatMap(group => group.items.map(item => item.to));
    expect(PRODUCT_ROUTES.filter(route => route.visibility === "menu").map(route => route.path)).toEqual(menuPaths);
    expect(CONTEXTUAL_ROUTES.map(route => route.path)).toEqual([
      "/app/tags/:id",
      "/app/engineering/visualization/process-screens",
      "/app/engineering/visualization/dashboards",
      "/app/system/users/org-chart",
    ]);
  });

  it("resolves parameterized details and keeps the browser title consistent across routes", () => {
    expect(routeMetadata("/app/tags/42")?.title).toBe("Tag Details");
    for (const route of PRODUCT_ROUTES) {
      const concrete = route.path.replace(":id", "42");
      expect(browserTitle(concrete)).toBe("EdgeGateway");
    }
    expect(browserTitle("/login")).toBe("EdgeGateway");
    expect(browserTitle("/dashboard")).toBe("EdgeGateway");
  });

  it("uses the declared role hierarchy for menu visibility", () => {
    expect(visibleNavigation("viewer").flatMap(group => group.items).every(item => item.minRole === "viewer")).toBe(true);
    expect(visibleNavigation("admin").flatMap(group => group.items)).toHaveLength(
      PRODUCT_NAVIGATION.flatMap(group => group.items).length,
    );
  });
});
