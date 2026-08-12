// =====================================================
// EdgeGateway — SCADA widget model
// layout_json içinde saklanan şema budur.
// =====================================================

export type WidgetType =
  // --- Süreç kontrolleri (SCADA ekranı) ---
  | "tank"
  | "pump"
  | "valve"
  | "pipe"
  | "motor"
  | "conveyor"
  | "gauge"
  | "indicator"
  | "toggle"
  | "multistate"
  | "valueLabel"
  // --- Etkileşimli kontroller (PLC'ye yazar) ---
  | "setpoint"
  | "commandToggle"
  | "pushButton"
  | "slider"
  // --- Yönetici kontrolleri (pano) ---
  | "kpiCard"
  | "barChart"
  | "trend"
  | "dial"
  | "alarmBadge"
  | "statusMatrix"
  | "rectangle" | "ellipse" | "line" | "text" | "navigation"
  | "fan" | "compressor" | "chiller" | "heatExchanger" | "sensor" | "electrical"
  | "symbolInstance" | "faceplateInstance";

/** Değer aralığına göre renk kuralı. En yüksek eşleşen kazanır. */
export interface ColorThreshold {
  /** Değer bu sınıra eşit veya büyükse renk uygulanır. */
  at: number;
  color: string;
  label?: string;
}

/** Çok durumlu etiket eşlemesi. */
export interface StateMapping {
  value: number;
  label: string;
  color: string;
}

/** Bir widget'ın canlı veriye bağlanma kuralları. */
export interface WidgetBinding {
  /** Birincil değer etiketi. */
  tagId?: string;

  /** Ölçek alt/üst sınırı (tank seviyesi, gösterge yayı). */
  min?: number;
  max?: number;

  unit?: string;
  decimals?: number;

  /** Değere göre renk eşikleri (yüksekten alçağa değerlendirilir). */
  thresholds?: ColorThreshold[];

  /** true → sıfırdan farklı değerde animasyon çalışır (pompa dönüşü vb.). */
  booleanAnimate?: boolean;

  /** İkili durum etiketleri. */
  trueLabel?: string;
  falseLabel?: string;

  /** Çok durumlu eşleme (multistate / valve). */
  states?: StateMapping[];

  /** Çoklu etiket kullanan widget'lar (trend, statusMatrix, barChart). */
  tagIds?: string[];
  /** Canonical semantic binding survives concrete Tag rebinding. */
  assetId?: string;
  semanticRole?: string;
  resolvedTagId?: string;
  qualityFallback?: "Unknown" | "Bad" | "Hidden";
}

/** Tuval üzerindeki tek bir widget. */
export interface WidgetModel {
  id: string;
  type: WidgetType;

  /** Piksel cinsinden konum/boyut (tuval koordinatları). */
  x: number;
  y: number;
  w: number;
  h: number;

  /** Katman sırası. */
  z: number;

  title?: string;
  /** Ana/temel renk (eşik kuralı yoksa kullanılır). */
  color?: string;

  binding?: WidgetBinding;
  name?: string;
  groupId?: string;
  locked?: boolean;
  hiddenInEditor?: boolean;
  visibleInRuntime?: boolean;
  templateId?: string;
  templateRevision?: number;
  assetId?: string;
  dynamic?: Record<string, unknown>;
}

/** Tuval genel ayarları (arka plan, ızgara). */
export interface CanvasSettings {
  background?: string;
  backgroundImage?: string;
  gridSize?: number;
  showGrid?: boolean;
  snapToGrid?: boolean;
  width?: number;
  height?: number;
}

/** layout_json içinde serileştirilen kök yapı. */
export interface LayoutDocument {
  widgets: WidgetModel[];
  canvas?: CanvasSettings;
}

// --------------------------------------------------- yardımcılar

export const DEFAULT_CANVAS: Required<CanvasSettings> = {
  background: "#0b1220",
  backgroundImage: "",
  gridSize: 10,
  showGrid: true,
  snapToGrid: true,
  width: 1920,
  height: 1080,
};

/**
 * layout_json metnini güvenle çözer.
 * Eski/bozuk içerikte boş belge döner — tasarımcı çökmemelidir.
 */
export function parseLayout(json: string | null | undefined): LayoutDocument {
  if (!json) return { widgets: [], canvas: { ...DEFAULT_CANVAS } };

  try {
    const parsed = JSON.parse(json);

    // Eski biçim: doğrudan widget dizisi.
    if (Array.isArray(parsed)) {
      return { widgets: parsed as WidgetModel[], canvas: { ...DEFAULT_CANVAS } };
    }

    if (parsed && typeof parsed === "object") {
      const doc = parsed as LayoutDocument;
      return {
        widgets: Array.isArray(doc.widgets) ? doc.widgets.map(w=>w.binding?.resolvedTagId?{...w,binding:{...w.binding,tagId:w.binding.resolvedTagId}}:w) : [],
        canvas: { ...DEFAULT_CANVAS, ...(doc.canvas ?? {}) },
      };
    }
  } catch (err) {
    console.error("Bozuk layout_json, boş tuval açılıyor:", err);
  }

  return { widgets: [], canvas: { ...DEFAULT_CANVAS } };
}

export function serializeLayout(doc: LayoutDocument): string {
  return JSON.stringify(doc);
}

/** Eşiklere göre rengi çözer; eşleşme yoksa varsayılanı döndürür. */
export function resolveColor(
  value: number,
  thresholds: ColorThreshold[] | undefined,
  fallback: string,
): string {
  if (!thresholds || thresholds.length === 0) return fallback;

  // En yüksek eşiği geçen kural kazanır.
  const sorted = [...thresholds].sort((a, b) => b.at - a.at);
  for (const t of sorted) {
    if (value >= t.at) return t.color;
  }
  return fallback;
}

/** Değeri 0..1 aralığına normalize eder (ölçek sınırlarına göre). */
export function normalize(value: number, min = 0, max = 100): number {
  if (!Number.isFinite(value)) return 0;
  if (max === min) return 0;
  return Math.min(1, Math.max(0, (value - min) / (max - min)));
}

export function formatValue(value: number | undefined, decimals = 1): string {
  if (value == null || !Number.isFinite(value)) return "—";
  return value.toFixed(decimals);
}

/** Yeni widget için türe göre makul varsayılanlar. */
export function createWidget(type: WidgetType, x: number, y: number, z: number): WidgetModel {
  const base: WidgetModel = {
    id: `w_${Math.random().toString(36).slice(2, 10)}`,
    type,
    x,
    y,
    w: 160,
    h: 160,
    z,
    color: "#22d3ee",
    binding: { min: 0, max: 100, decimals: 1 },
  };

  switch (type) {
    case "tank":
      return { ...base, w: 140, h: 200, title: "Tank" };
    case "pump":
      return { ...base, w: 130, h: 130, title: "Pump", binding: { ...base.binding, booleanAnimate: true } };
    case "valve":
      return { ...base, w: 130, h: 110, title: "Valve" };
    case "pipe":
      return { ...base, w: 220, h: 56, title: "Pipe", color: "#22d3ee" };
    case "motor":
      return { ...base, w: 130, h: 130, title: "Motor", color: "#22c55e",
               binding: { ...base.binding, booleanAnimate: true } };
    case "conveyor":
      return { ...base, w: 220, h: 90, title: "Conveyor", color: "#22d3ee" };
    case "gauge":
    case "dial":
      return { ...base, w: 180, h: 160, title: "Gauge" };
    case "indicator":
      return { ...base, w: 110, h: 110, title: "Status" };
    case "toggle":
      return { ...base, w: 150, h: 90, title: "Switch" };
    case "multistate":
      return { ...base, w: 190, h: 80, title: "State" };
    case "valueLabel":
      return { ...base, w: 190, h: 90, title: "Value" };
    case "setpoint":
      return { ...base, w: 180, h: 120, title: "Setpoint" };
    case "commandToggle":
      return { ...base, w: 160, h: 110, title: "Cmd Switch", color: "#22c55e" };
    case "pushButton":
      return { ...base, w: 160, h: 110, title: "Command", color: "#dc2626",
               binding: { ...base.binding, max: 1, trueLabel: "SEND" } };
    case "slider":
      return { ...base, w: 220, h: 130, title: "Slider", color: "#f59e0b" };
    case "kpiCard":
      return { ...base, w: 230, h: 120, title: "KPI" };
    case "barChart":
      return { ...base, w: 340, h: 220, title: "Comparison", binding: { ...base.binding, tagIds: [] } };
    case "trend":
      return { ...base, w: 480, h: 260, title: "Trend", binding: { ...base.binding, tagIds: [] } };
    case "alarmBadge":
      return { ...base, w: 200, h: 110, title: "Active Alarms" };
    case "statusMatrix":
      return { ...base, w: 340, h: 200, title: "Status Matrix", binding: { ...base.binding, tagIds: [] } };
    default:
      return base;
  }
}
