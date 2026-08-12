// =====================================================
// EdgeGateway — Bileşen paleti
// Sürükle-bırak veya tıkla-ekle ile tuvale bileşen ekler.
// =====================================================

import { WIDGET_DEFINITIONS } from "../scada-widgets/registry";
import type { WidgetType } from "../scada-widgets/types";
import type { LayoutType } from "@/api/scada";
import { LAYOUT_TYPES } from "@/api/scada";

interface Props {
  layoutType: LayoutType;
  onAdd: (type: WidgetType) => void;
}

export default function Palette({ layoutType, onAdd }: Props) {
  // SCADA ekranında süreç bileşenleri önce, panoda yönetici bileşenleri önce.
  const primaryGroup =
    layoutType === LAYOUT_TYPES.ScadaProcess ? "process" : "executive";

  const groups = [
    {
      key: primaryGroup,
      title: primaryGroup === "process" ? "Process Controls" : "Executive Controls",
    },
    // Yazma yapan bileşenler ayrı grupta — operatör kontrolleri.
    { key: "control", title: "Control (writes to PLC)" },
    {
      key: primaryGroup === "process" ? "executive" : "process",
      title: primaryGroup === "process" ? "Executive Controls" : "Process Controls",
    },
  ] as const;

  return (
    <div className="h-full bg-slate-950/60 overflow-y-auto" data-testid="widget-library">
      {groups.map((g) => (
        <div key={g.key}>
          <div className="px-3 py-2 text-[10px] uppercase tracking-wider text-slate-500 sticky top-0 bg-slate-950/95 backdrop-blur">
            {g.title}
          </div>
          <div className="grid grid-cols-2 gap-1.5 px-2 pb-3">
            {WIDGET_DEFINITIONS.filter((d) => d.group === g.key).map((def) => {
              const Icon = def.icon;
              return (
                <button
                  key={def.type}
                  draggable
                  onDragStart={(e) => {
                    e.dataTransfer.setData("application/x-edge-widget", def.type);
                    e.dataTransfer.effectAllowed = "copy";
                  }}
                  onClick={() => onAdd(def.type)}
                  title={`${def.label} — drag to the canvas or click to add`}
                  aria-label={`Add ${def.label} to canvas`}
                  className="flex flex-col items-center gap-1 p-2 rounded border border-slate-800 bg-slate-900/60 hover:border-cyan-700 hover:bg-slate-800/60 transition-colors cursor-grab active:cursor-grabbing"
                >
                  <Icon size={16} className="text-cyan-400" />
                  <span className="text-[9px] text-slate-300 text-center leading-tight">
                    {def.label}
                  </span>
                </button>
              );
            })}
          </div>
        </div>
      ))}
    </div>
  );
}
