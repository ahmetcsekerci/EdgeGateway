// =====================================================
// EdgeGateway — Widget kayıt defteri
// Palet, tuval ve denetçi tek kaynaktan beslenir.
// =====================================================

import type { ComponentType } from "react";
import {
  Cylinder,
  Fan,
  Gauge,
  CircleDot,
  ToggleLeft,
  Tag,
  Hash,
  LayoutGrid,
  BarChart3,
  Activity,
  CircleGauge,
  BellRing,
  Grid3x3,
  SlidersHorizontal,
  Power,
  MousePointerClick,
  Keyboard,
  Cog,
  Waypoints,
  MoveHorizontal,
  Boxes,
} from "lucide-react";
import type { WidgetType } from "./types";
import {
  TankWidget,
  PumpWidget,
  ValveWidget,
  PipeWidget,
  MotorWidget,
  ConveyorWidget,
  GaugeWidget,
  IndicatorWidget,
  ToggleWidget,
  MultiStateWidget,
  ValueLabelWidget,
  type WidgetProps,
} from "./ProcessWidgets";
import {
  SetpointWidget,
  CommandToggleWidget,
  PushButtonWidget,
  SliderWidget,
} from "./ControlWidgets";
import {
  KpiCardWidget,
  BarChartWidget,
  DialWidget,
  AlarmBadgeWidget,
  StatusMatrixWidget,
} from "./ExecutiveWidgets";
import { TrendWidget } from "./TrendWidget";
import { FaceplateInstanceWidget, SymbolInstanceWidget } from "./TemplateWidgets";

export interface WidgetDefinition {
  type: WidgetType;
  label: string;
  icon: ComponentType<{ size?: number; className?: string }>;
  component: ComponentType<WidgetProps>;
  /** Palette grubu. */
  group: "process" | "executive" | "control";
  /** Tek etiket yerine etiket listesi kullanır. */
  multiTag?: boolean;
  /** Canlı veri bağlantısı gerektirmez. */
  noBinding?: boolean;
  /** PLC'ye yazma yapar — SBO onayı zorunludur. */
  isControl?: boolean;
}

export const WIDGET_DEFINITIONS: WidgetDefinition[] = [
  {
    type: "symbolInstance", label: "Symbol Template", icon: Boxes,
    component: SymbolInstanceWidget, group: "process",
  },
  {
    type: "faceplateInstance", label: "Faceplate Template", icon: Gauge,
    component: FaceplateInstanceWidget, group: "process",
  },
  // ---------- Süreç ----------
  {
    type: "tank",
    label: "Tank",
    icon: Cylinder,
    component: TankWidget,
    group: "process",
  },
  {
    type: "pump",
    label: "Pump",
    icon: Fan,
    component: PumpWidget,
    group: "process",
  },
  {
    type: "valve",
    label: "Valve",
    icon: LayoutGrid,
    component: ValveWidget,
    group: "process",
  },
  {
    type: "pipe",
    label: "Pipe / Flow",
    icon: Waypoints,
    component: PipeWidget,
    group: "process",
  },
  {
    type: "motor",
    label: "Motor",
    icon: Cog,
    component: MotorWidget,
    group: "process",
  },
  {
    type: "conveyor",
    label: "Conveyor",
    icon: MoveHorizontal,
    component: ConveyorWidget,
    group: "process",
  },
  {
    type: "gauge",
    label: "Gauge",
    icon: Gauge,
    component: GaugeWidget,
    group: "process",
  },
  {
    type: "indicator",
    label: "Indicator",
    icon: CircleDot,
    component: IndicatorWidget,
    group: "process",
  },
  {
    type: "toggle",
    label: "Switch",
    icon: ToggleLeft,
    component: ToggleWidget,
    group: "process",
  },
  {
    type: "multistate",
    label: "State Label",
    icon: Tag,
    component: MultiStateWidget,
    group: "process",
  },
  {
    type: "valueLabel",
    label: "Value",
    icon: Hash,
    component: ValueLabelWidget,
    group: "process",
  },

  // ---------- Kontrol (yazma — SBO onaylı) ----------
  {
    type: "setpoint",
    label: "Setpoint",
    icon: Keyboard,
    component: SetpointWidget,
    group: "control",
    isControl: true,
  },
  {
    type: "commandToggle",
    label: "Cmd Switch",
    icon: Power,
    component: CommandToggleWidget,
    group: "control",
    isControl: true,
  },
  {
    type: "pushButton",
    label: "Push Button",
    icon: MousePointerClick,
    component: PushButtonWidget,
    group: "control",
    isControl: true,
  },
  {
    type: "slider",
    label: "Slider",
    icon: SlidersHorizontal,
    component: SliderWidget,
    group: "control",
    isControl: true,
  },

  // ---------- Yönetici ----------
  {
    type: "kpiCard",
    label: "KPI Card",
    icon: Hash,
    component: KpiCardWidget,
    group: "executive",
  },
  {
    type: "barChart",
    label: "Bar Chart",
    icon: BarChart3,
    component: BarChartWidget,
    group: "executive",
    multiTag: true,
  },
  {
    type: "trend",
    label: "Trend",
    icon: Activity,
    component: TrendWidget,
    group: "executive",
    multiTag: true,
  },
  {
    type: "dial",
    label: "Gauge Dial",
    icon: CircleGauge,
    component: DialWidget,
    group: "executive",
  },
  {
    type: "alarmBadge",
    label: "Alarm Count",
    icon: BellRing,
    component: AlarmBadgeWidget,
    group: "executive",
    noBinding: true,
  },
  {
    type: "statusMatrix",
    label: "Status Matrix",
    icon: Grid3x3,
    component: StatusMatrixWidget,
    group: "executive",
    multiTag: true,
  },
];

const BY_TYPE = new Map(WIDGET_DEFINITIONS.map((d) => [d.type, d]));

export function getWidgetDefinition(
  type: WidgetType,
): WidgetDefinition | undefined {
  return BY_TYPE.get(type);
}

/** Bilinmeyen tip için görünür bir yer tutucu (sessiz boşluk yerine). */
export function UnknownWidget({ type }: { type: string }) {
  return (
    <div className="w-full h-full flex items-center justify-center border border-dashed border-red-800 rounded text-[10px] text-red-300 text-center px-1">
      Bilinmeyen widget: {type}
    </div>
  );
}
