// =====================================================
// EdgeGateway — Etkileşimli kontrol widget'ları
//
// GÜVENLİK: Bu widget'lar PLC'ye GERÇEK yazma komutu gönderir.
// Her komut, Select-Before-Operate (SBO) onay penceresinden geçmek
// ZORUNDADIR — doğrudan yazan bir yol bilerek bırakılmamıştır.
// Sunucu ayrıca erişim denetimi yapar ve her denemeyi kaydeder.
// =====================================================

import { createContext, useCallback, useContext, useEffect, useState } from "react";
import { AlertTriangle, Check, Loader2, Lock, X } from "lucide-react";
import { writeTag } from "@/api/scada";
import type { TagDefinition } from "@/api/types";
import { useTagValue } from "@/telemetry/useTelemetry";
import { formatValue, normalize, resolveColor, type WidgetModel } from "./types";
import type { WidgetProps } from "./ProcessWidgets";

// --------------------------------------------------------------- SBO modal

interface PendingCommand {
  tagId: string;
  tagRowId: number;
  currentValue: number | undefined;
  newValue: number;
  unit?: string;
  label: string;
}

/**
 * Select-Before-Operate onay penceresi.
 * Operatör komutu açıkça onaylayana kadar hiçbir yazma gerçekleşmez.
 */
export function ControlConfirmModal({
  command,
  onCancel,
  onConfirmed,
}: {
  command: PendingCommand | null;
  onCancel: () => void;
  onConfirmed: (result: { success: boolean; message: string }) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Escape ile iptal — operatör yanlışlıkla açtıysa hızlı çıkış.
  useEffect(() => {
    if (!command) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !busy) onCancel();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [command, busy, onCancel]);

  if (!command) return null;

  const execute = async () => {
    setBusy(true);
    setError(null);
    try {
      // Kullanıcı kimliği sunucuda JWT'den alınır (istemci userId göndermez).
      const result = await writeTag(command.tagRowId, command.newValue);
      onConfirmed({
        success: true,
        message: `${command.tagId} = ${result.newValue} yazıldı (önceki ${result.oldValue ?? "—"}).`,
      });
    } catch (err) {
      const message = err instanceof Error ? err.message : "Yazma başarısız";
      setError(message);
      onConfirmed({ success: false, message });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center bg-black/70 p-4">
      <div className="bg-slate-900 border-2 border-amber-600 rounded-lg w-full max-w-md shadow-2xl">
        <div className="flex items-center gap-2 px-4 py-3 border-b border-amber-800 bg-amber-950/50">
          <AlertTriangle size={18} className="text-amber-400 shrink-0" />
          <h3 className="text-sm font-bold text-amber-200">
            Kontrol Komutu Onayı (Select-Before-Operate)
          </h3>
        </div>

        <div className="p-4 space-y-3">
          <p className="text-sm text-slate-300">
            <span className="font-semibold text-white">{command.label}</span> bileşeni
            üzerinden sahaya yazma komutu gönderilecek.
          </p>

          <div className="rounded border border-slate-700 bg-slate-950 divide-y divide-slate-800 text-sm">
            <Row label="Etiket" value={command.tagId} mono />
            <Row
              label="Mevcut değer"
              value={
                command.currentValue != null
                  ? `${command.currentValue.toFixed(2)}${command.unit ? " " + command.unit : ""}`
                  : "—"
              }
            />
            <Row
              label="Yeni değer"
              value={`${command.newValue}${command.unit ? " " + command.unit : ""}`}
              highlight
            />
          </div>

          <p className="text-[11px] text-slate-500 flex items-start gap-1.5">
            <Lock size={12} className="shrink-0 mt-0.5" />
            Bu işlem denetim kaydına işlenir ve fiziksel süreci etkileyebilir.
          </p>

          {error && (
            <div className="px-3 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-xs">
              {error}
            </div>
          )}
        </div>

        <div className="px-4 py-3 border-t border-slate-800 flex justify-end gap-2">
          <button
            onClick={onCancel}
            disabled={busy}
            className="flex items-center gap-1.5 px-4 py-2 rounded text-xs bg-slate-800 text-slate-300 hover:bg-slate-700 disabled:opacity-50"
          >
            <X size={13} /> İptal
          </button>
          <button
            onClick={execute}
            disabled={busy}
            className="flex items-center gap-1.5 px-5 py-2 rounded text-xs font-semibold bg-amber-600 text-white hover:bg-amber-500 disabled:opacity-50"
          >
            {busy ? <Loader2 size={13} className="animate-spin" /> : <Check size={13} />}
            Komutu Uygula
          </button>
        </div>
      </div>
    </div>
  );
}

function Row({
  label, value, mono, highlight,
}: {
  label: string; value: string; mono?: boolean; highlight?: boolean;
}) {
  return (
    <div className="flex justify-between px-3 py-2">
      <span className="text-slate-500 text-xs">{label}</span>
      <span
        className={`${mono ? "font-mono text-xs" : "text-sm font-semibold"} ${
          highlight ? "text-amber-300" : "text-slate-200"
        } truncate ml-3`}
        title={value}
      >
        {value}
      </span>
    </div>
  );
}

// ------------------------------------------------- ortak kontrol altyapısı

/**
 * Kontrol widget'ları için ortak durum: widget'ın bağlı olduğu etiketin
 * veritabanı satır kimliğini ve yazılabilirliğini çözer.
 */
function useControlTarget(widget: WidgetModel, tags: TagDefinition[]) {
  const tagId = widget.binding?.tagId;
  const tv = useTagValue(tagId);
  const tag = tags.find((t) => t.tagId === tagId);

  return {
    tagId,
    tag,
    currentValue: tv?.value,
    rowId: tag?.id ?? null,
    // Yazılamayan/eksik etiket kontrolü devre dışı bırakır.
    writable: !!tag && tag.writable === true && !tag.isCalculated,
    reason: !tagId
      ? "Etiket bağlı değil"
      : !tag
        ? "Etiket bulunamadı"
        : tag.isCalculated
          ? "Hesaplanan etiket — yazılamaz"
          : !tag.writable
            ? "Salt okunur (AccessLevel)"
            : null,
  };
}

/**
 * Kontrol bağlamı: tuval bileşen imzasını değiştirmeden kontrol
 * widget'larına etiket kataloğunu, etkileşim durumunu ve SBO geri çağrısını
 * taşır. Tasarım modunda <c>interactive=false</c> olduğundan komut gönderilemez.
 */
export interface ControlContextValue {
  tags: TagDefinition[];
  interactive: boolean;
  onRequestWrite: (command: PendingCommand) => void;
}

const ControlContext = createContext<ControlContextValue>({
  tags: [],
  interactive: false,
  onRequestWrite: () => undefined,
});

export const ControlProvider = ControlContext.Provider;

export function useControlContext(): ControlContextValue {
  return useContext(ControlContext);
}

function Shell({
  title, disabledReason, children,
}: {
  title?: string; disabledReason: string | null; children: React.ReactNode;
}) {
  return (
    <div className="w-full h-full flex flex-col select-none">
      {title && (
        <div className="text-[10px] uppercase tracking-wider text-slate-400 px-1 pb-1 truncate flex items-center gap-1">
          {title}
          {disabledReason && (
            <Lock size={9} className="text-slate-600 shrink-0" />
          )}
        </div>
      )}
      <div className="flex-1 min-h-0 flex flex-col items-center justify-center gap-1">
        {children}
        {disabledReason && (
          <span className="text-[9px] text-slate-600 text-center px-1 leading-tight">
            {disabledReason}
          </span>
        )}
      </div>
    </div>
  );
}

// ------------------------------------------------------------- Setpoint

/** Sayısal ayar noktası girişi — SBO onayıyla yazar. */
export function SetpointWidget({ widget }: WidgetProps) {
  const { tags, interactive, onRequestWrite } = useControlContext();
  const { tagId, currentValue, rowId, writable, reason } = useControlTarget(widget, tags);
  const [draft, setDraft] = useState("");
  const b = widget.binding ?? {};

  const submit = () => {
    const value = Number(draft);
    if (!interactive || !writable || rowId == null || !Number.isFinite(value)) return;

    onRequestWrite({
      tagId: tagId!,
      tagRowId: rowId,
      currentValue,
      newValue: value,
      unit: b.unit,
      label: widget.title ?? "Setpoint",
    });
    setDraft("");
  };

  return (
    <Shell title={widget.title} disabledReason={interactive ? reason : "Tasarım modu"}>
      <div className="text-center">
        <div className="text-lg font-bold text-white tabular-nums">
          {formatValue(currentValue, b.decimals ?? 1)}
          {b.unit && <span className="text-[10px] ml-0.5 text-slate-400">{b.unit}</span>}
        </div>
        <div className="text-[9px] text-slate-500">mevcut</div>
      </div>
      <div className="flex gap-1 w-full px-2">
        <input
          type="number"
          value={draft}
          disabled={!interactive || !writable}
          placeholder="yeni…"
          onChange={(e) => setDraft(e.target.value)}
          onKeyDown={(e) => e.key === "Enter" && submit()}
          className="flex-1 min-w-0 px-2 py-1 rounded bg-slate-950 border border-slate-700 text-xs text-slate-100 disabled:opacity-40"
        />
        <button
          onClick={submit}
          disabled={!interactive || !writable || draft === ""}
          className="px-2 py-1 rounded text-xs bg-amber-600 text-white hover:bg-amber-500 disabled:opacity-30 shrink-0"
        >
          Set
        </button>
      </div>
    </Shell>
  );
}

// ----------------------------------------------------- Command toggle

/** Yazılabilir ikili anahtar — tıklayınca 0/1 komutu için SBO açar. */
export function CommandToggleWidget({ widget }: WidgetProps) {
  const { tags, interactive, onRequestWrite } = useControlContext();
  const { tagId, currentValue, rowId, writable, reason } = useControlTarget(widget, tags);
  const on = (currentValue ?? 0) !== 0;
  const color = resolveColor(currentValue ?? 0, widget.binding?.thresholds, widget.color ?? "#22c55e");

  const toggle = () => {
    if (!interactive || !writable || rowId == null) return;
    onRequestWrite({
      tagId: tagId!,
      tagRowId: rowId,
      currentValue,
      newValue: on ? 0 : 1,
      label: widget.title ?? "Switch",
    });
  };

  return (
    <Shell title={widget.title} disabledReason={interactive ? reason : "Tasarım modu"}>
      <button
        onClick={toggle}
        disabled={!interactive || !writable}
        className="relative rounded-full border border-slate-600 transition-colors disabled:opacity-40 disabled:cursor-not-allowed"
        style={{ width: 56, height: 30, background: on ? color : "#334155" }}
      >
        <div
          className="absolute top-[3px] rounded-full bg-white shadow"
          style={{ width: 22, height: 22, left: on ? 30 : 4, transition: "left 220ms ease-out" }}
        />
      </button>
      <span className="text-[11px] text-slate-300 font-medium">
        {on
          ? (widget.binding?.trueLabel ?? "ON")
          : (widget.binding?.falseLabel ?? "OFF")}
      </span>
    </Shell>
  );
}

// ------------------------------------------------------- Push button

/** Anlık (momentary) komut düğmesi — sabit bir değer yazar. */
export function PushButtonWidget({ widget }: WidgetProps) {
  const { tags, interactive, onRequestWrite } = useControlContext();
  const { tagId, currentValue, rowId, writable, reason } = useControlTarget(widget, tags);

  // Yazılacak değer: ölçek max (varsayılan 1).
  const commandValue = widget.binding?.max ?? 1;

  const press = () => {
    if (!interactive || !writable || rowId == null) return;
    onRequestWrite({
      tagId: tagId!,
      tagRowId: rowId,
      currentValue,
      newValue: commandValue,
      unit: widget.binding?.unit,
      label: widget.title ?? "Command",
    });
  };

  return (
    <Shell title={widget.title} disabledReason={interactive ? reason : "Tasarım modu"}>
      <button
        onClick={press}
        disabled={!interactive || !writable}
        className="px-4 py-2 rounded-md font-bold text-sm text-white shadow-lg active:translate-y-px disabled:opacity-40 disabled:cursor-not-allowed"
        style={{ background: widget.color ?? "#dc2626" }}
      >
        {widget.binding?.trueLabel ?? "SEND"}
      </button>
      <span className="text-[9px] text-slate-500 font-mono">→ {commandValue}</span>
    </Shell>
  );
}

// ------------------------------------------------------------ Slider

/** Kaydırıcı ayar noktası — bırakıldığında SBO onayı ister. */
export function SliderWidget({ widget }: WidgetProps) {
  const { tags, interactive, onRequestWrite } = useControlContext();
  const { tagId, currentValue, rowId, writable, reason } = useControlTarget(widget, tags);
  const b = widget.binding ?? {};
  const min = b.min ?? 0;
  const max = b.max ?? 100;

  // Sürüklerken yerel durum; bırakılınca komut.
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? currentValue ?? min;

  const commit = useCallback(() => {
    if (draft == null) return;
    if (!interactive || !writable || rowId == null) {
      setDraft(null);
      return;
    }
    onRequestWrite({
      tagId: tagId!,
      tagRowId: rowId,
      currentValue,
      newValue: draft,
      unit: b.unit,
      label: widget.title ?? "Slider",
    });
    setDraft(null);
  }, [draft, interactive, writable, rowId, tagId, currentValue, b.unit, widget.title, onRequestWrite]);

  return (
    <Shell title={widget.title} disabledReason={interactive ? reason : "Tasarım modu"}>
      <div className="text-base font-bold text-white tabular-nums">
        {formatValue(shown, b.decimals ?? 1)}
        {b.unit && <span className="text-[10px] ml-0.5 text-slate-400">{b.unit}</span>}
      </div>
      <input
        type="range"
        min={min}
        max={max}
        step={(max - min) / 100}
        value={shown}
        disabled={!interactive || !writable}
        onChange={(e) => setDraft(Number(e.target.value))}
        onPointerUp={commit}
        onKeyUp={(e) => e.key === "Enter" && commit()}
        className="w-[85%] accent-amber-500 disabled:opacity-40"
      />
      <div className="w-[85%] flex justify-between text-[9px] text-slate-600">
        <span>{min}</span>
        <span>{max}</span>
      </div>
      {/* Görsel doluluk göstergesi */}
      <div className="w-[85%] h-1 bg-slate-800 rounded overflow-hidden">
        <div
          className="h-full"
          style={{
            width: `${normalize(shown, min, max) * 100}%`,
            background: widget.color ?? "#f59e0b",
          }}
        />
      </div>
    </Shell>
  );
}

export type { PendingCommand };
