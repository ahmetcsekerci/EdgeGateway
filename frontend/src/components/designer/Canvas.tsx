// =====================================================
// EdgeGateway — SCADA tasarım tuvali
//
// Hafif, bağımlılıksız sürükle-bırak motoru: widget'lar mutlak
// konumlandırılır, pointer olaylarıyla taşınır/boyutlandırılır ve
// ızgaraya kenetlenir.
//
// Zoom & Pan:
//   • Ctrl + Scroll  → yakınlaştır / uzaklaştır (imleç merkezli)
//   • Orta tuş sürükle → tuvali kaydır
//   • Alt çubuk kontrol çubuğu: yakınlaştır / sıfırla / uzaklaştır
// =====================================================

import React, { useCallback, useEffect, useRef, useState } from "react";
import type { CanvasSettings, WidgetModel } from "../scada-widgets/types";
import { DEFAULT_CANVAS } from "../scada-widgets/types";
import { getWidgetDefinition, UnknownWidget } from "../scada-widgets/registry";
import { ZoomIn, ZoomOut, RotateCcw, Scan } from "lucide-react";

// ── Types ──────────────────────────────────
type DragMode = "move" | "resize";

interface DragState {
  mode: DragMode;
  id: string;
  startX: number;
  startY: number;
  origX: number;
  origY: number;
  origW: number;
  origH: number;
  origins: Record<string,{x:number;y:number}>;
}

interface PanState {
  startX: number;
  startY: number;
  origPanX: number;
  origPanY: number;
}

interface Props {
  widgets: WidgetModel[];
  canvas?: CanvasSettings;
  designMode: boolean;
  selectedId: string | null;
  onSelect: (id: string | null) => void;
  selectedIds?: string[];
  onSelectionChange?: (ids: string[]) => void;
  onChange: (widgets: WidgetModel[]) => void;
  /** Palet öğesi tuvale bırakıldığında. */
  onDropWidget?: (type: string, x: number, y: number) => void;
}

// ── Constants ──────────────────────────────
const MIN_W = 60;
const MIN_H = 50;
const MIN_ZOOM = 0.2;
const MAX_ZOOM = 3.0;
const ZOOM_STEP = 0.05;
const PAN_BUTTON = 1; // middle mouse button

// ── Component ──────────────────────────────
export default function DesignerCanvas({
  widgets,
  canvas,
  designMode,
  selectedId,
  onSelect,
  selectedIds = selectedId ? [selectedId] : [],
  onSelectionChange,
  onChange,
  onDropWidget,
}: Props) {
  const settings = { ...DEFAULT_CANVAS, ...(canvas ?? {}) };
  const rootRef = useRef<HTMLDivElement>(null);
  const dragRef = useRef<DragState | null>(null);
  const panRef = useRef<PanState | null>(null);
  const [dragging, setDragging] = useState(false);

  // Zoom & Pan state
  const [zoom, setZoom] = useState(1);
  const [panX, setPanX] = useState(0);
  const [panY, setPanY] = useState(0);

  // ── Snap to grid ──────────────────────
  const snap = useCallback(
    (v: number) => {
      if (!settings.snapToGrid) return v;
      const g = settings.gridSize || 1;
      return Math.round(v / g) * g;
    },
    [settings.gridSize,settings.snapToGrid],
  );

  // ── Widget drag (pointer level) ───────
  useEffect(() => {
    if (!dragging) return;

    const onMove = (e: PointerEvent) => {
      const st = dragRef.current;
      if (!st) return;

      const dx = (e.clientX - st.startX) / zoom;
      const dy = (e.clientY - st.startY) / zoom;

      onChange(
        widgets.map((w) => {
          if (st.mode==="move"&&st.origins[w.id]) return {...w,x:Math.max(0,snap(st.origins[w.id].x+dx)),y:Math.max(0,snap(st.origins[w.id].y+dy))};
          if (w.id !== st.id) return w;

          return {
            ...w,
            w: Math.max(MIN_W, snap(st.origW + dx)),
            h: Math.max(MIN_H, snap(st.origH + dy)),
          };
        }),
      );
    };

    const onUp = () => {
      dragRef.current = null;
      setDragging(false);
    };

    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", onUp);
    return () => {
      window.removeEventListener("pointermove", onMove);
      window.removeEventListener("pointerup", onUp);
    };
  }, [dragging, widgets, onChange, snap, zoom]);

  const beginDrag = (
    e: React.PointerEvent,
    widget: WidgetModel,
    mode: DragMode,
  ) => {
    if (!designMode) return;
    e.preventDefault();
    e.stopPropagation();

    const additive=e.ctrlKey||e.metaKey||e.shiftKey;
    const next=additive?(selectedIds.includes(widget.id)?selectedIds.filter(x=>x!==widget.id):[...selectedIds,widget.id]):(widget.groupId?widgets.filter(x=>x.groupId===widget.groupId).map(x=>x.id):[widget.id]);
    onSelectionChange?.(next); onSelect(next.at(-1)??null);
    if(widget.locked)return;
    dragRef.current = {
      mode,
      id: widget.id,
      startX: e.clientX,
      startY: e.clientY,
      origX: widget.x,
      origY: widget.y,
      origW: widget.w,
      origH: widget.h,
      origins:Object.fromEntries(widgets.filter(w=>next.includes(w.id)&&!w.locked).map(w=>[w.id,{x:w.x,y:w.y}])),
    };
    setDragging(true);
  };

  // ── Canvas pan (middle-button drag) ───
  useEffect(() => {
    const el = rootRef.current;
    if (!el) return;

    const onMouseDown = (e: MouseEvent) => {
      if (e.button !== PAN_BUTTON) return;
      e.preventDefault();
      panRef.current = {
        startX: e.clientX,
        startY: e.clientY,
        origPanX: panX,
        origPanY: panY,
      };

      const onMouseMove = (ev: MouseEvent) => {
        const st = panRef.current;
        if (!st) return;
        setPanX(st.origPanX + ev.clientX - st.startX);
        setPanY(st.origPanY + ev.clientY - st.startY);
      };

      const onMouseUp = () => {
        panRef.current = null;
        window.removeEventListener("mousemove", onMouseMove);
        window.removeEventListener("mouseup", onMouseUp);
      };

      window.addEventListener("mousemove", onMouseMove);
      window.addEventListener("mouseup", onMouseUp);
    };

    el.addEventListener("mousedown", onMouseDown);
    return () => el.removeEventListener("mousedown", onMouseDown);
  }, [panX, panY]);

  // ── Zoom via Ctrl+Wheel ────────────────
  useEffect(() => {
    const el = rootRef.current;
    if (!el) return;

    const onWheel = (e: WheelEvent) => {
      if (!e.ctrlKey && !e.metaKey) return; // only zoom on ctrl/cmd scroll
      e.preventDefault();

      const direction = e.deltaY > 0 ? -1 : 1;
      setZoom((prev) => {
        const next = prev + direction * ZOOM_STEP;
        return Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, next));
      });
    };

    el.addEventListener("wheel", onWheel, { passive: false });
    return () => el.removeEventListener("wheel", onWheel);
  }, []);

  const zoomIn = useCallback(
    () => setZoom((z) => Math.min(MAX_ZOOM, z + ZOOM_STEP * 4)),
    [],
  );
  const zoomOut = useCallback(
    () => setZoom((z) => Math.max(MIN_ZOOM, z - ZOOM_STEP * 4)),
    [],
  );
  const zoomReset = useCallback(() => {
    setZoom(1);
    setPanX(0);
    setPanY(0);
  }, []);
  const zoomFit = useCallback(() => {
    const el = rootRef.current;
    if (!el) return;
    const next = Math.min((el.clientWidth - 32) / settings.width, (el.clientHeight - 32) / settings.height);
    setZoom(Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, next)));
    setPanX(16); setPanY(16);
  }, [settings.height, settings.width]);

  // ── Keyboard: move selected widget ─────
  useEffect(() => {
    if (!designMode || !selectedId) return;

    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (target && ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName))
        return;

      const step = e.shiftKey
        ? (settings.gridSize || 10) * 5
        : settings.gridSize || 10;

      let dx = 0;
      let dy = 0;

      switch (e.key) {
        case "ArrowLeft":
          dx = -step;
          break;
        case "ArrowRight":
          dx = step;
          break;
        case "ArrowUp":
          dy = -step;
          break;
        case "ArrowDown":
          dy = step;
          break;
        default:
          return;
      }

      e.preventDefault();
      onChange(
        widgets.map((w) =>
          w.id === selectedId
            ? {
                ...w,
                x: Math.max(0, w.x + dx),
                y: Math.max(0, w.y + dy),
              }
            : w,
        ),
      );
    };

    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [designMode, selectedId, widgets, onChange, settings.gridSize]);

  // ── Grid style ─────────────────────────
  // showGrid arka plan stilinin bir parçasıdır (Grid Engineering teması):
  // hem tasarımda hem çalışma zamanı önizlemesinde görünür.
  const gridStyle = settings.showGrid
    ? {
        backgroundImage:
          "linear-gradient(to right, rgba(148,163,184,.14) 1px, transparent 1px)," +
          "linear-gradient(to bottom, rgba(148,163,184,.14) 1px, transparent 1px)",
        backgroundSize: `${settings.gridSize}px ${settings.gridSize}px`,
      }
    : {};

  // ── Render ─────────────────────────────
  return (
    <div className="relative w-full h-full overflow-auto select-none">
      {/* === Scrollable canvas area === */}
      <div
        ref={rootRef}
        className="relative w-full h-full overflow-auto"
        style={{
          background: settings.background,
          backgroundImage: settings.backgroundImage
            ? `url(${settings.backgroundImage})`
            : undefined,
          backgroundSize: settings.backgroundImage ? "cover" : undefined,
          backgroundPosition: "center",
        }}
        onPointerDown={() => designMode && onSelect(null)}
        onDragOver={(e) => {
          if (designMode && onDropWidget) e.preventDefault();
        }}
        onDrop={(e) => {
          if (!designMode || !onDropWidget) return;
          e.preventDefault();
          const type = e.dataTransfer.getData("application/x-edge-widget");
          if (!type) return;
          const rect = e.currentTarget.getBoundingClientRect();
          // Transform screen coords back to canvas coords
          const canvasX = (e.clientX - rect.left - panX) / zoom;
          const canvasY = (e.clientY - rect.top - panY) / zoom;
          onDropWidget(
            type,
            snap(Math.max(0, canvasX)),
            snap(Math.max(0, canvasY)),
          );
        }}
      >
        {/* Transformed content layer */}
        <div
          className="absolute inset-0 origin-top-left"
          style={{
            transform: `translate(${panX}px, ${panY}px) scale(${zoom})`,
            width: settings.width,
            height: settings.height,
          }}
        >
          {/* ızgara katmanı */}
          <div
            className="absolute inset-0 pointer-events-none"
            style={gridStyle}
          />

          {widgets.length === 0 && designMode && (
            <div className="absolute inset-0 flex items-center justify-center pointer-events-none">
              <p className="text-slate-600 text-sm text-center px-6">
                Soldaki paletten bir bileşen sürükleyin
                <br />
                <span className="text-xs">
                  veya bileşene tıklayıp tuvale ekleyin
                </span>
              </p>
            </div>
          )}

          {[...widgets]
            .sort((a, b) => (a.z ?? 0) - (b.z ?? 0))
            .map((widget) => {
              if (designMode && widget.hiddenInEditor) return null;
              if (!designMode && widget.visibleInRuntime === false) return null;
              const def = getWidgetDefinition(widget.type as never);
              const Component = def?.component;
              const selected = designMode && selectedIds.includes(widget.id);

              return (
                <div
                  key={widget.id}
                  className={`absolute ${designMode ? "cursor-grab" : ""}`}
                  style={{
                    left: widget.x,
                    top: widget.y,
                    width: widget.w,
                    height: widget.h,
                    zIndex: widget.z ?? 0,
                    outline: selected ? "2px solid #22d3ee" : undefined,
                    outlineOffset: 2,
                    borderRadius: 6,
                  }}
                  onPointerDown={(e) => beginDrag(e, widget, "move")}
                >
                  {/* Tasarım modunda widget içi etkileşimi engelle. */}
                  <div
                    className={
                      designMode
                        ? "pointer-events-none w-full h-full"
                        : "w-full h-full"
                    }
                  >
                    {Component ? (
                      <Component widget={widget} />
                    ) : (
                      <UnknownWidget type={widget.type} />
                    )}
                  </div>

                  {selected && (
                    <>
                      {/* boyutlandırma tutamacı */}
                      <div
                        className="absolute -right-1 -bottom-1 w-3.5 h-3.5 bg-cyan-400 rounded-sm cursor-nwse-resize border border-slate-900"
                        onPointerDown={(e) => beginDrag(e, widget, "resize")}
                      />
                      {/* konum/boyut rozeti */}
                      <div className="absolute -top-5 left-0 text-[9px] text-cyan-300 font-mono whitespace-nowrap bg-slate-900/80 px-1 rounded">
                        {widget.type} · {widget.w}×{widget.h}
                      </div>
                    </>
                  )}
                </div>
              );
            })}
        </div>
      </div>

      {/* === Zoom controls (alt çubuk) === */}
      {designMode && (
        <div
          className="absolute bottom-3 left-1/2 -translate-x-1/2 flex items-center gap-1 bg-slate-900/90 border border-slate-700/60 rounded-lg px-2.5 py-1.5 backdrop-blur-sm z-50"
          onPointerDown={(e) => e.stopPropagation()}
        >
          <button
            onClick={zoomOut}
            disabled={zoom <= MIN_ZOOM}
            className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800 disabled:opacity-30 transition-colors"
            aria-label="Zoom out"
          >
            <ZoomOut size={14} />
          </button>
          <button
            onClick={zoomReset}
            className="px-2 py-0.5 rounded text-[11px] font-mono text-slate-300 hover:text-white hover:bg-slate-800 transition-colors"
            aria-label="Reset zoom"
          >
            {Math.round(zoom * 100)}%
          </button>
          <button
            onClick={zoomIn}
            disabled={zoom >= MAX_ZOOM}
            className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800 disabled:opacity-30 transition-colors"
            aria-label="Zoom in"
          >
            <ZoomIn size={14} />
          </button>
          <div className="w-px h-3 bg-slate-700 mx-0.5" />
          <button
            onClick={zoomFit}
            className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800 transition-colors"
            aria-label="Fit canvas to workspace"
            title="Fit canvas to workspace"
          >
            <Scan size={13} />
          </button>
          <button onClick={zoomReset} className="p-1 rounded text-slate-400 hover:text-slate-200 hover:bg-slate-800" aria-label="Reset canvas view" title="Reset canvas view"><RotateCcw size={13}/></button>
        </div>
      )}
    </div>
  );
}
