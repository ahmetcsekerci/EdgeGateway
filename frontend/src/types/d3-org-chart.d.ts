// Minimal ambient types for d3-org-chart (ships no bundled declarations).
// Only the fluent surface used by OrgChartPage is modeled; all builders are
// chainable and return the chart instance.
declare module "d3-org-chart" {
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  export class OrgChart<Datum = any> {
    container(el: HTMLElement | string): this;
    data(data: Datum[]): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    nodeContent(fn: (d: any, i: number, arr: any[], state: any) => string): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    nodeWidth(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    nodeHeight(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    childrenMargin(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    compactMarginBetween(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    compactMarginPair(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    siblingsMargin(fn: (d: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    neighbourMargin(fn: (a: any, b: any) => number): this;
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    onNodeClick(fn: (d: any) => void): this;
    render(): this;
    fit(): this;
    expandAll(): this;
    collapseAll(): this;
    zoomIn(): this;
    zoomOut(): this;
    setExpanded(id: string, expanded?: boolean): this;
    clear(): this;
  }
}
