import { useEffect, useState } from "react";
import { Boxes, Gauge, X } from "lucide-react";
import { useTagValue, useTelemetryConnected } from "@/telemetry/useTelemetry";
import type { WidgetProps } from "./ProcessWidgets";
import { formatValue } from "./types";
import { runtimeQuality } from "@/scada/runtime";

/** Compact, bounded representation for a published Symbol Template instance. */
export function SymbolInstanceWidget({ widget }: WidgetProps) {
  const value = useTagValue(widget.binding?.tagId);
  const connected = useTelemetryConnected();
  const quality = runtimeQuality(value, connected);
  const displayValue = quality === "Good" || quality === "Uncertain";
  return <div className="w-full h-full min-w-0 overflow-hidden rounded border border-cyan-900/70 bg-slate-950/80 p-2 flex flex-col items-center justify-center text-center">
    <Boxes size={Math.min(28, Math.max(16, widget.h / 4))} className="shrink-0 text-cyan-400" />
    <strong className="max-w-full truncate text-xs text-slate-100">{widget.title || widget.name || "Symbol"}</strong>
    <span className={`max-w-full truncate font-mono text-[10px] ${displayValue ? "text-slate-400" : "text-amber-400"}`}>{displayValue && value ? formatValue(value.value, widget.binding?.decimals ?? 1) : quality}</span>
  </div>;
}

/**
 * Faceplates open in a bounded, internally scrolling operator panel. The
 * trigger remains usable at small widget dimensions and no nested panel can
 * escape the workstation viewport.
 */
export function FaceplateInstanceWidget({ widget }: WidgetProps) {
  const [open, setOpen] = useState(false);
  const value = useTagValue(widget.binding?.tagId);
  const connected = useTelemetryConnected();
  const quality = runtimeQuality(value, connected);
  const displayValue = quality === "Good" || quality === "Uncertain";
  const close = () => setOpen(false);
  useEffect(() => {
    if (!open) return;
    const onKey = (event: KeyboardEvent) => { if (event.key === "Escape") setOpen(false); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [open]);
  return <>
    <button type="button" onClick={() => setOpen(true)} aria-label={`Open ${widget.title || "Faceplate"}`} className="w-full h-full min-w-0 overflow-hidden rounded border border-violet-800/70 bg-slate-950/85 p-2 flex flex-col items-center justify-center hover:border-violet-500 focus-visible:ring-2 focus-visible:ring-violet-400">
      <Gauge size={20} className="shrink-0 text-violet-400" />
      <strong className="max-w-full truncate text-xs text-slate-100">{widget.title || widget.name || "Faceplate"}</strong>
      <span className="max-w-full truncate text-[9px] text-slate-500">Open equipment details</span>
    </button>
    {open && <div className="fixed inset-0 z-[65] flex items-center justify-center bg-black/45 p-4 sm:p-8" role="presentation" onMouseDown={(event) => { if (event.target === event.currentTarget) close(); }}>
      <section role="dialog" aria-modal="true" aria-label={widget.title || "Equipment Faceplate"} className="flex max-h-[min(720px,85vh)] w-[min(560px,92vw)] flex-col overflow-hidden rounded-xl border border-violet-700/60 bg-slate-950 shadow-2xl">
        <header className="flex shrink-0 items-center justify-between gap-3 border-b border-slate-800 px-4 py-3">
          <div className="min-w-0"><h2 className="truncate text-sm font-semibold text-white">{widget.title || widget.name || "Equipment Faceplate"}</h2><p className="truncate font-mono text-[10px] text-slate-500">Template {widget.templateId || "unassigned"} · revision {widget.templateRevision ?? "draft"}</p></div>
          <button type="button" onClick={close} aria-label="Close Faceplate" className="shrink-0 rounded p-2 text-slate-400 hover:bg-slate-800 hover:text-white focus-visible:ring-2 focus-visible:ring-violet-400"><X size={17}/></button>
        </header>
        <div className="min-h-0 flex-1 overflow-y-auto p-4 space-y-3">
          <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-4"><div className="text-[10px] uppercase tracking-wide text-slate-500">Current value</div><div className={`mt-1 text-2xl font-semibold tabular-nums ${displayValue ? "text-white" : "text-amber-400"}`}>{displayValue && value ? formatValue(value.value, widget.binding?.decimals ?? 1) : "—"}<span className="ml-1 text-xs text-slate-400">{displayValue ? widget.binding?.unit : ""}</span></div><div className="mt-1 text-xs text-slate-400">Quality: {quality}</div></div>
          <p className="text-xs leading-5 text-slate-400">Template controls and semantic-role bindings remain governed by the published SCADA definition. This bounded panel scrolls internally when template content grows.</p>
        </div>
      </section>
    </div>}
  </>;
}
