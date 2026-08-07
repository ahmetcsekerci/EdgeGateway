// =====================================================
// EdgeGateway — Özellik denetçisi (tag binding inspector)
//
// Seçili bileşenin görsel özelliklerini canlı etiketlere bağlar:
//   • Birincil değer  → tank seviyesi / gösterge / etiket metni
//   • Renk eşikleri   → değer aralığına göre renk
//   • İkili animasyon → true iken pompa döner
//   • Durum eşlemesi  → sayısal değer → metin + renk
// =====================================================

import { useMemo, useState } from "react";
import { Trash2, Copy, ArrowUp, ArrowDown, Plus, X, Image } from "lucide-react";
import type { TagDefinition } from "@/api/types";
import type {
  CanvasSettings,
  ColorThreshold,
  StateMapping,
  WidgetBinding,
  WidgetModel,
} from "../scada-widgets/types";
import { DEFAULT_CANVAS } from "../scada-widgets/types";
import { getWidgetDefinition } from "../scada-widgets/registry";
import { useTagValue } from "@/telemetry/useTelemetry";

interface Props {
  widget: WidgetModel | null;
  tags: TagDefinition[];
  onChange: (widget: WidgetModel) => void;
  onDelete: () => void;
  onDuplicate: () => void;
  onLayer: (direction: "front" | "back") => void;
  /** Tuval (arka plan) ayarları — hiçbir widget seçili değilken düzenlenir. */
  canvas?: CanvasSettings;
  onCanvasChange?: (canvas: CanvasSettings) => void;
}

export default function Inspector({
  widget,
  tags,
  onChange,
  onDelete,
  onDuplicate,
  onLayer,
  canvas,
  onCanvasChange,
}: Props) {
  if (!widget) {
    return (
      <CanvasSettingsPanel
        canvas={{ ...DEFAULT_CANVAS, ...(canvas ?? {}) }}
        onChange={(next) => onCanvasChange?.(next)}
      />
    );
  }

  const def = getWidgetDefinition(widget.type);
  const binding = widget.binding ?? {};

  const patch = (changes: Partial<WidgetModel>) => onChange({ ...widget, ...changes });
  const patchBinding = (changes: Partial<WidgetBinding>) =>
    onChange({ ...widget, binding: { ...binding, ...changes } });

  return (
    <div className="w-72 shrink-0 border-l border-slate-800 bg-slate-950/60 overflow-y-auto">
      {/* başlık + eylemler */}
      <div className="px-3 py-2.5 border-b border-slate-800 flex items-center justify-between sticky top-0 bg-slate-950/95 backdrop-blur z-10">
        <div className="min-w-0">
          <div className="text-xs font-semibold text-white truncate">
            {def?.label ?? widget.type}
          </div>
          <div className="text-[10px] text-slate-500 font-mono truncate">{widget.id}</div>
        </div>
        <div className="flex gap-0.5 shrink-0">
          <IconBtn title="Öne getir" onClick={() => onLayer("front")}><ArrowUp size={13} /></IconBtn>
          <IconBtn title="Arkaya gönder" onClick={() => onLayer("back")}><ArrowDown size={13} /></IconBtn>
          <IconBtn title="Çoğalt" onClick={onDuplicate}><Copy size={13} /></IconBtn>
          <IconBtn title="Sil" danger onClick={onDelete}><Trash2 size={13} /></IconBtn>
        </div>
      </div>

      <Section title="Genel">
        <Field label="Başlık">
          <input
            className={inputCls}
            value={widget.title ?? ""}
            onChange={(e) => patch({ title: e.target.value })}
          />
        </Field>
        <div className="grid grid-cols-2 gap-2">
          <Field label="X"><NumInput value={widget.x} onChange={(v) => patch({ x: v })} /></Field>
          <Field label="Y"><NumInput value={widget.y} onChange={(v) => patch({ y: v })} /></Field>
          <Field label="Genişlik"><NumInput value={widget.w} onChange={(v) => patch({ w: Math.max(40, v) })} /></Field>
          <Field label="Yükseklik"><NumInput value={widget.h} onChange={(v) => patch({ h: Math.max(40, v) })} /></Field>
        </div>
        <Field label="Temel renk">
          <div className="flex gap-2 items-center">
            <input
              type="color"
              className="w-8 h-7 rounded bg-slate-900 border border-slate-700"
              value={widget.color ?? "#22d3ee"}
              onChange={(e) => patch({ color: e.target.value })}
            />
            <input
              className={inputCls}
              value={widget.color ?? "#22d3ee"}
              onChange={(e) => patch({ color: e.target.value })}
            />
          </div>
        </Field>
      </Section>

      {/* ---------------- Etiket bağlama ---------------- */}
      {!def?.noBinding && (
        <Section title="Tag Binding">
          {def?.multiTag ? (
            <MultiTagPicker
              tags={tags}
              selected={binding.tagIds ?? []}
              onChange={(tagIds) => patchBinding({ tagIds })}
            />
          ) : (
            <>
              <Field label="Etiket (birincil değer)">
                <TagPicker
                  tags={tags}
                  value={binding.tagId}
                  onChange={(tagId) => patchBinding({ tagId })}
                />
              </Field>
              <LivePreview tagId={binding.tagId} />
            </>
          )}

          <div className="grid grid-cols-2 gap-2">
            <Field label="Ölçek min"><NumInput value={binding.min ?? 0} onChange={(v) => patchBinding({ min: v })} /></Field>
            <Field label="Ölçek max"><NumInput value={binding.max ?? 100} onChange={(v) => patchBinding({ max: v })} /></Field>
            <Field label="Birim">
              <input className={inputCls} value={binding.unit ?? ""} onChange={(e) => patchBinding({ unit: e.target.value })} />
            </Field>
            <Field label="Ondalık">
              <NumInput value={binding.decimals ?? 1} onChange={(v) => patchBinding({ decimals: Math.max(0, Math.min(6, v)) })} />
            </Field>
          </div>
        </Section>
      )}

      {/* ---------------- Renk eşikleri ---------------- */}
      {!def?.noBinding && (
        <Section title="Color Thresholds">
          <p className="text-[10px] text-slate-500 mb-2">
            Değer eşiğe eşit/büyükse renk uygulanır. En yüksek eşleşen kazanır.
          </p>
          <ThresholdEditor
            thresholds={binding.thresholds ?? []}
            onChange={(thresholds) => patchBinding({ thresholds })}
          />
        </Section>
      )}

      {/* ---------------- İkili animasyon ---------------- */}
      {(widget.type === "pump" || widget.type === "indicator" || widget.type === "toggle") && (
        <Section title="Boolean Animation">
          <label className="flex items-center gap-2 text-xs text-slate-300">
            <input
              type="checkbox"
              checked={binding.booleanAnimate !== false}
              onChange={(e) => patchBinding({ booleanAnimate: e.target.checked })}
              className="rounded bg-slate-800 border-slate-600 accent-cyan-500"
            />
            Değer ≠ 0 iken animasyon çalışsın
          </label>
          <div className="grid grid-cols-2 gap-2 mt-2">
            <Field label="TRUE etiketi">
              <input className={inputCls} value={binding.trueLabel ?? ""} placeholder="RUNNING"
                onChange={(e) => patchBinding({ trueLabel: e.target.value })} />
            </Field>
            <Field label="FALSE etiketi">
              <input className={inputCls} value={binding.falseLabel ?? ""} placeholder="STOPPED"
                onChange={(e) => patchBinding({ falseLabel: e.target.value })} />
            </Field>
          </div>
        </Section>
      )}

      {/* ---------------- Durum eşlemesi ---------------- */}
      {(widget.type === "multistate" || widget.type === "valve") && (
        <Section title="State Mapping">
          <StateEditor
            states={binding.states ?? []}
            onChange={(states) => patchBinding({ states })}
          />
        </Section>
      )}
    </div>
  );
}

// ------------------------------------------------------------ alt bileşenler

const inputCls =
  "w-full px-2 py-1 rounded bg-slate-900 border border-slate-700 text-xs text-slate-200 focus:outline-none focus:border-cyan-600";

function IconBtn({
  children, onClick, title, danger,
}: {
  children: React.ReactNode; onClick: () => void; title: string; danger?: boolean;
}) {
  return (
    <button
      title={title}
      onClick={onClick}
      className={`p-1 rounded hover:bg-slate-800 ${danger ? "text-red-400 hover:text-red-300" : "text-slate-400 hover:text-slate-200"}`}
    >
      {children}
    </button>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div className="px-3 py-3 border-b border-slate-800 space-y-2">
      <div className="text-[10px] uppercase tracking-wider text-slate-500">{title}</div>
      {children}
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block">
      <span className="text-[10px] text-slate-400">{label}</span>
      <div className="mt-0.5">{children}</div>
    </label>
  );
}

function NumInput({ value, onChange }: { value: number; onChange: (v: number) => void }) {
  return (
    <input
      type="number"
      className={inputCls}
      value={Number.isFinite(value) ? value : 0}
      onChange={(e) => onChange(Number(e.target.value) || 0)}
    />
  );
}

/** Otomatik tamamlamalı etiket seçici. */
function TagPicker({
  tags, value, onChange,
}: {
  tags: TagDefinition[]; value?: string; onChange: (v: string) => void;
}) {
  const listId = useMemo(() => `tags-${Math.random().toString(36).slice(2, 8)}`, []);

  return (
    <>
      <input
        className={`${inputCls} font-mono`}
        list={listId}
        value={value ?? ""}
        placeholder="etiket seçin veya yazın…"
        onChange={(e) => onChange(e.target.value)}
      />
      <datalist id={listId}>
        {tags.map((t) => (
          <option key={t.tagId} value={t.tagId}>
            {t.name || t.tagId}
          </option>
        ))}
      </datalist>
    </>
  );
}

/** Çoklu etiket seçici (trend, bar chart, status matrix). */
function MultiTagPicker({
  tags, selected, onChange,
}: {
  tags: TagDefinition[]; selected: string[]; onChange: (v: string[]) => void;
}) {
  const [draft, setDraft] = useState("");

  const add = (tagId: string) => {
    const id = tagId.trim();
    if (!id || selected.includes(id)) return;
    onChange([...selected, id]);
    setDraft("");
  };

  return (
    <div className="space-y-1.5">
      <span className="text-[10px] text-slate-400">Etiketler ({selected.length})</span>

      <div className="flex gap-1">
        <TagPicker tags={tags} value={draft} onChange={setDraft} />
        <button
          onClick={() => add(draft)}
          disabled={!draft.trim()}
          className="px-2 rounded bg-cyan-600 text-white text-xs disabled:opacity-40 shrink-0"
          title="Ekle"
        >
          <Plus size={13} />
        </button>
      </div>

      <div className="space-y-1 max-h-36 overflow-y-auto">
        {selected.map((id) => (
          <div key={id} className="flex items-center gap-1 bg-slate-900 border border-slate-800 rounded px-1.5 py-1">
            <span className="text-[10px] font-mono text-slate-300 truncate flex-1" title={id}>{id}</span>
            <button
              onClick={() => onChange(selected.filter((s) => s !== id))}
              className="text-slate-500 hover:text-red-400 shrink-0"
            >
              <X size={11} />
            </button>
          </div>
        ))}
        {selected.length === 0 && (
          <p className="text-[10px] text-slate-600 italic">Henüz etiket eklenmedi.</p>
        )}
      </div>
    </div>
  );
}

/** Seçili etiketin canlı değerini gösterir — bağlamanın doğruluğunu anında doğrular. */
function LivePreview({ tagId }: { tagId?: string }) {
  const tv = useTagValue(tagId);
  if (!tagId) return null;

  return (
    <div className="flex items-center justify-between bg-slate-900 border border-slate-800 rounded px-2 py-1">
      <span className="text-[10px] text-slate-500">canlı değer</span>
      {tv ? (
        <span className="text-xs font-mono text-cyan-300 tabular-nums">
          {tv.value.toFixed(2)}
          <span className={`ml-1.5 ${tv.quality === 0 ? "text-emerald-400" : "text-amber-400"}`}>
            ●
          </span>
        </span>
      ) : (
        <span className="text-[10px] text-slate-600">veri yok</span>
      )}
    </div>
  );
}

function ThresholdEditor({
  thresholds, onChange,
}: {
  thresholds: ColorThreshold[]; onChange: (v: ColorThreshold[]) => void;
}) {
  const update = (i: number, patch: Partial<ColorThreshold>) =>
    onChange(thresholds.map((t, idx) => (idx === i ? { ...t, ...patch } : t)));

  return (
    <div className="space-y-1.5">
      {thresholds.map((t, i) => (
        <div key={i} className="flex items-center gap-1.5">
          <span className="text-[10px] text-slate-500 shrink-0">≥</span>
          <input
            type="number"
            className={`${inputCls} w-16`}
            value={t.at}
            onChange={(e) => update(i, { at: Number(e.target.value) || 0 })}
          />
          <input
            type="color"
            className="w-8 h-7 rounded bg-slate-900 border border-slate-700 shrink-0"
            value={t.color}
            onChange={(e) => update(i, { color: e.target.value })}
          />
          <button
            onClick={() => onChange(thresholds.filter((_, idx) => idx !== i))}
            className="text-slate-500 hover:text-red-400 shrink-0"
          >
            <X size={12} />
          </button>
        </div>
      ))}

      <button
        onClick={() => onChange([...thresholds, { at: 80, color: "#ef4444" }])}
        className="flex items-center gap-1 text-[10px] text-cyan-400 hover:text-cyan-300"
      >
        <Plus size={11} /> Eşik ekle
      </button>
    </div>
  );
}

// ── Tuval (arka plan) ayar paneli ─────────────────────────────────────────

/** Hazır arka plan temaları. */
const CANVAS_PRESETS: {
  id: string;
  label: string;
  background: string;
  showGrid: boolean;
}[] = [
  { id: "industrial-dark", label: "Industrial Dark", background: "#0f172a", showGrid: false },
  { id: "control-room-light", label: "Control Room Light", background: "#f8fafc", showGrid: false },
  { id: "grid-engineering", label: "Grid Engineering", background: "#1e293b", showGrid: true },
];

const GRID_IMG =
  "linear-gradient(to right, rgba(148,163,184,.35) 1px, transparent 1px)," +
  "linear-gradient(to bottom, rgba(148,163,184,.35) 1px, transparent 1px)";

/** <input type="color"> yalnızca #rrggbb kabul eder; değilse güvenli varsayılan. */
const toHexInput = (c: string | undefined) =>
  c && /^#[0-9a-fA-F]{6}$/.test(c) ? c : "#0f172a";

/**
 * Hiçbir widget seçili değilken gösterilir. Tuval arka planını hazır temalar,
 * özel renk seçici ve ızgara ayarlarıyla düzenler. Değişiklikler layout_json'a
 * yazılır → Kiosk çalışma zamanında birebir aynı arka plan render edilir.
 */
function CanvasSettingsPanel({
  canvas,
  onChange,
}: {
  canvas: CanvasSettings;
  onChange: (canvas: CanvasSettings) => void;
}) {
  const bg = canvas.background ?? DEFAULT_CANVAS.background;
  const patch = (p: Partial<CanvasSettings>) => onChange({ ...canvas, ...p });
  const activePreset = CANVAS_PRESETS.find(
    (p) =>
      p.background.toLowerCase() === (bg ?? "").toLowerCase() &&
      !!p.showGrid === !!canvas.showGrid,
  );

  return (
    <div className="w-72 shrink-0 border-l border-slate-800 bg-slate-950/60 overflow-y-auto">
      <div className="px-3 py-2.5 border-b border-slate-800 sticky top-0 bg-slate-950/95 backdrop-blur z-10">
        <div className="text-xs font-semibold text-white flex items-center gap-1.5">
          <Image size={13} /> Canvas Settings
        </div>
        <div className="text-[10px] text-slate-500 mt-0.5">
          Bileşen seçili değil — tuval arka planı
        </div>
      </div>

      <Section title="Arka plan teması">
        <div className="grid grid-cols-1 gap-1.5">
          {CANVAS_PRESETS.map((p) => (
            <button
              key={p.id}
              onClick={() => patch({ background: p.background, showGrid: p.showGrid })}
              className={`flex items-center gap-2 px-2 py-1.5 rounded border text-left text-[11px] transition-colors ${
                activePreset?.id === p.id
                  ? "border-cyan-500 bg-cyan-950/30 text-cyan-100"
                  : "border-slate-800 hover:border-slate-600 text-slate-300"
              }`}
            >
              <span
                className="w-6 h-6 rounded border border-slate-700 shrink-0"
                style={{
                  background: p.background,
                  backgroundImage: p.showGrid ? GRID_IMG : undefined,
                  backgroundSize: "6px 6px",
                }}
              />
              <span className="flex-1">{p.label}</span>
              <span className="font-mono text-[9px] text-slate-500">
                {p.background}
              </span>
            </button>
          ))}
        </div>
      </Section>

      <Section title="Özel renk">
        <Field label="Arka plan rengi (hex / RGB)">
          <div className="flex items-center gap-2">
            <input
              type="color"
              value={toHexInput(bg)}
              onChange={(e) => patch({ background: e.target.value })}
              title="Renk seçici"
              className="w-9 h-8 rounded bg-slate-900 border border-slate-700 shrink-0 cursor-pointer p-0"
            />
            <input
              className={`${inputCls} font-mono`}
              value={bg ?? ""}
              onChange={(e) => patch({ background: e.target.value })}
              placeholder="#0f172a"
            />
          </div>
        </Field>
      </Section>

      <Section title="Izgara">
        <label className="flex items-center gap-2 text-[11px] text-slate-300">
          <input
            type="checkbox"
            checked={!!canvas.showGrid}
            onChange={(e) => patch({ showGrid: e.target.checked })}
            className="rounded bg-slate-800 border-slate-600 accent-cyan-500"
          />
          Izgara çizgilerini göster (tasarım + çalışma zamanı)
        </label>
        <Field label="Izgara boyutu (px)">
          <input
            type="number"
            min={2}
            max={100}
            value={canvas.gridSize ?? DEFAULT_CANVAS.gridSize}
            onChange={(e) =>
              patch({ gridSize: Math.max(2, Number(e.target.value) || 10) })
            }
            className={inputCls}
          />
        </Field>
      </Section>
    </div>
  );
}

function StateEditor({
  states, onChange,
}: {
  states: StateMapping[]; onChange: (v: StateMapping[]) => void;
}) {
  const update = (i: number, patch: Partial<StateMapping>) =>
    onChange(states.map((s, idx) => (idx === i ? { ...s, ...patch } : s)));

  return (
    <div className="space-y-1.5">
      {states.map((s, i) => (
        <div key={i} className="flex items-center gap-1.5">
          <input
            type="number"
            className={`${inputCls} w-12`}
            value={s.value}
            onChange={(e) => update(i, { value: Number(e.target.value) || 0 })}
          />
          <input
            className={inputCls}
            value={s.label}
            placeholder="etiket"
            onChange={(e) => update(i, { label: e.target.value })}
          />
          <input
            type="color"
            className="w-8 h-7 rounded bg-slate-900 border border-slate-700 shrink-0"
            value={s.color}
            onChange={(e) => update(i, { color: e.target.value })}
          />
          <button
            onClick={() => onChange(states.filter((_, idx) => idx !== i))}
            className="text-slate-500 hover:text-red-400 shrink-0"
          >
            <X size={12} />
          </button>
        </div>
      ))}

      <button
        onClick={() =>
          onChange([...states, { value: states.length, label: `STATE ${states.length}`, color: "#22c55e" }])
        }
        className="flex items-center gap-1 text-[10px] text-cyan-400 hover:text-cyan-300"
      >
        <Plus size={11} /> Durum ekle
      </button>
    </div>
  );
}
