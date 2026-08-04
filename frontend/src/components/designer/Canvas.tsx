// =====================================================
// EdgeGateway — SCADA tasarım tuvali
//
// Hafif, bağımlılıksız sürükle-bırak motoru: widget'lar mutlak
// konumlandırılır, pointer olaylarıyla taşınır/boyutlandırılır ve
// ızgaraya kenetlenir. (react-grid-layout gibi bir bağımlılık eklemek
// yerine serbest yerleşim tercih edildi — P&ID ekranları ızgaraya
// oturmayan konumlar gerektirir.)
// =====================================================

import { useCallback, useEffect, useRef, useState } from "react";
import type { CanvasSettings, WidgetModel } from "../scada-widgets/types";
import { DEFAULT_CANVAS } from "../scada-widgets/types";
import { getWidgetDefinition, UnknownWidget } from "../scada-widgets/registry";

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
}

interface Props {
  widgets: WidgetModel[];
  canvas?: CanvasSettings;
  designMode: boolean;
  selectedId: string | null;
  onSelect: (id: string | null) => void;
  onChange: (widgets: WidgetModel[]) => void;
  /** Palet öğesi tuvale bırakıldığında. */
  onDropWidget?: (type: string, x: number, y: number) => void;
}

const MIN_W = 60;
const MIN_H = 50;

export default function DesignerCanvas({
  widgets,
  canvas,
  designMode,
  selectedId,
  onSelect,
  onChange,
  onDropWidget,
}: Props) {
  const settings = { ...DEFAULT_CANVAS, ...(canvas ?? {}) };
  const rootRef = useRef<HTMLDivElement>(null);
  const dragRef = useRef<DragState | null>(null);
  const [dragging, setDragging] = useState(false);

  const snap = useCallback(
    (v: number) => {
      const g = settings.gridSize || 1;
      return Math.round(v / g) * g;
    },
    [settings.gridSize],
  );

  // ---- pointer sürükleme (window seviyesinde: imleç widget'tan çıksa da sürer) ----
  useEffect(() => {
    if (!dragging) return;

    const onMove = (e: PointerEvent) => {
      const st = dragRef.current;
      if (!st) return;

      const dx = e.clientX - st.startX;
      const dy = e.clientY - st.startY;

      onChange(
        widgets.map((w) => {
          if (w.id !== st.id) return w;

          if (st.mode === "move") {
            return {
              ...w,
              x: Math.max(0, snap(st.origX + dx)),
              y: Math.max(0, snap(st.origY + dy)),
            };
          }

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
  }, [dragging, widgets, onChange, snap]);

  const beginDrag = (e: React.PointerEvent, widget: WidgetModel, mode: DragMode) => {
    if (!designMode) return;
    e.preventDefault();
    e.stopPropagation();

    onSelect(widget.id);
    dragRef.current = {
      mode,
      id: widget.id,
      startX: e.clientX,
      startY: e.clientY,
      origX: widget.x,
      origY: widget.y,
      origW: widget.w,
      origH: widget.h,
    };
    setDragging(true);
  };

  // ---- klavye: seçili widget'ı ok tuşlarıyla taşı ----
  useEffect(() => {
    if (!designMode || !selectedId) return;

    const onKey = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (target && ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName)) return;

      const step = e.shiftKey ? (settings.gridSize || 10) * 5 : settings.gridSize || 10;
      let dx = 0;
      let dy = 0;

      switch (e.key) {
        case "ArrowLeft": dx = -step; break;
        case "ArrowRight": dx = step; break;
        case "ArrowUp": dy = -step; break;
        case "ArrowDown": dy = step; break;
        default: return;
      }

      e.preventDefault();
      onChange(
        widgets.map((w) =>
          w.id === selectedId
            ? { ...w, x: Math.max(0, w.x + dx), y: Math.max(0, w.y + dy) }
            : w,
        ),
      );
    };

    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [designMode, selectedId, widgets, onChange, settings.gridSize]);

  const gridStyle = settings.showGrid && designMode
    ? {
        backgroundImage:
          "linear-gradient(to right, rgba(148,163,184,.10) 1px, transparent 1px)," +
          "linear-gradient(to bottom, rgba(148,163,184,.10) 1px, transparent 1px)",
        backgroundSize: `${settings.gridSize}px ${settings.gridSize}px`,
      }
    : {};

  return (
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
        cursor: dragging ? "grabbing" : undefined,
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
        onDropWidget(
          type,
          snap(e.clientX - rect.left + e.currentTarget.scrollLeft),
          snap(e.clientY - rect.top + e.currentTarget.scrollTop),
        );
      }}
    >
      {/* ızgara katmanı */}
      <div className="absolute inset-0 pointer-events-none" style={gridStyle} />

      {widgets.length === 0 && designMode && (
        <div className="absolute inset-0 flex items-center justify-center pointer-events-none">
          <p className="text-slate-600 text-sm text-center px-6">
            Soldaki paletten bir bileşen sürükleyin
            <br />
            <span className="text-xs">veya bileşene tıklayıp tuvale ekleyin</span>
          </p>
        </div>
      )}

      {[...widgets]
        .sort((a, b) => (a.z ?? 0) - (b.z ?? 0))
        .map((widget) => {
          const def = getWidgetDefinition(widget.type);
          const Component = def?.component;
          const selected = designMode && selectedId === widget.id;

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
              {/* Tasarım modunda widget içi etkileşimi engelle (sürükleme öncelikli). */}
              <div className={designMode ? "pointer-events-none w-full h-full" : "w-full h-full"}>
                {Component ? <Component widget={widget} /> : <UnknownWidget type={widget.type} />}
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
  );
}
