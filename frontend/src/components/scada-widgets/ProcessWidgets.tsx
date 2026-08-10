// =====================================================
// EdgeGateway — Endüstriyel süreç widget'ları (SCADA ekranı)
//
// Her widget YALNIZCA kendi etiketine abone olur (useTagValue);
// böylece canlı veri tuvalin tamamını yeniden render etmez.
// =====================================================

import { useTagValue } from "@/telemetry/useTelemetry";
import {
  formatValue,
  normalize,
  resolveColor,
  type WidgetModel,
} from "./types";

export interface WidgetProps {
  widget: WidgetModel;
}

/** Widget'ın canlı sayısal değerini ve çözülmüş rengini verir. */
function useWidgetValue(widget: WidgetModel) {
  const tv = useTagValue(widget.binding?.tagId);
  const value = tv?.value;
  const color = resolveColor(
    value ?? 0,
    widget.binding?.thresholds,
    widget.color ?? "#22d3ee",
  );
  // quality: 0=Good, 1=Uncertain, 2=Bad
  const stale = tv == null || tv.quality !== 0;
  return { value, color, stale, tv };
}

/** Ortak çerçeve: başlık + gövde. */
function Frame({
  title,
  children,
  stale,
}: {
  title?: string;
  children: React.ReactNode;
  stale?: boolean;
}) {
  return (
    <div className="w-full h-full flex flex-col select-none">
      {title && (
        <div className="text-[10px] uppercase tracking-wider text-slate-400 px-1 pb-1 truncate flex items-center gap-1">
          {title}
          {stale && (
            <span
              title="Canlı veri yok / kalite kötü"
              className="w-1.5 h-1.5 rounded-full bg-amber-400 shrink-0"
            />
          )}
        </div>
      )}
      <div className="flex-1 min-h-0 flex items-center justify-center">
        {children}
      </div>
    </div>
  );
}

// ------------------------------------------------------------------ Tank

/** Sıvı seviyesi animasyonlu endüstriyel tank. */
export function TankWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const b = widget.binding ?? {};
  const pct = normalize(value ?? 0, b.min ?? 0, b.max ?? 100);

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="relative w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 100 150" className="h-full w-auto" preserveAspectRatio="xMidYMid meet">
          {/* gövde */}
          <rect
            x="10" y="10" width="80" height="130" rx="10"
            fill="#0f172a" stroke="#475569" strokeWidth="2"
          />
          {/* sıvı — yükseklik seviyeye göre animasyonlu */}
          <clipPath id={`clip-${widget.id}`}>
            <rect x="12" y="12" width="76" height="126" rx="9" />
          </clipPath>
          <g clipPath={`url(#clip-${widget.id})`}>
            <rect
              x="12"
              y={12 + 126 * (1 - pct)}
              width="76"
              height={126 * pct}
              fill={color}
              opacity="0.75"
              style={{ transition: "y 400ms ease-out, height 400ms ease-out" }}
            />
            {/* yüzey çizgisi */}
            <rect
              x="12"
              y={12 + 126 * (1 - pct)}
              width="76"
              height="2.5"
              fill={color}
              style={{ transition: "y 400ms ease-out" }}
            />
          </g>
          {/* seviye çizgileri */}
          {[0.25, 0.5, 0.75].map((f) => (
            <line
              key={f}
              x1="10" x2="22"
              y1={12 + 126 * (1 - f)} y2={12 + 126 * (1 - f)}
              stroke="#64748b" strokeWidth="1"
            />
          ))}
        </svg>
        <div className="absolute inset-0 flex items-center justify-center pointer-events-none">
          <div className="text-center">
            <div className="text-lg font-bold text-white drop-shadow">
              {formatValue(value, b.decimals ?? 1)}
              <span className="text-[10px] ml-0.5 text-slate-300">{b.unit}</span>
            </div>
            <div className="text-[10px] text-slate-400">{Math.round(pct * 100)}%</div>
          </div>
        </div>
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------------ Pump

/** Çalışırken dönen çark animasyonlu santrifüj pompa. */
export function PumpWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const running = (value ?? 0) !== 0;
  const animate = widget.binding?.booleanAnimate !== false && running;

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="relative w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 100 100" className="h-full w-auto">
          {/* salyangoz gövde */}
          <circle cx="50" cy="50" r="30" fill="#1e293b" stroke="#475569" strokeWidth="2" />
          {/* emme/basma ağızları */}
          <rect x="78" y="42" width="18" height="16" fill="#334155" stroke="#475569" strokeWidth="1.5" />
          <rect x="42" y="4" width="16" height="18" fill="#334155" stroke="#475569" strokeWidth="1.5" />
          {/* çark */}
          <g
            style={
              animate
                ? { transformOrigin: "50px 50px", animation: "edge-spin 1.1s linear infinite" }
                : { transformOrigin: "50px 50px" }
            }
          >
            {[0, 60, 120, 180, 240, 300].map((deg) => (
              <rect
                key={deg}
                x="48.5" y="26" width="3" height="24" rx="1.5"
                fill={running ? color : "#475569"}
                transform={`rotate(${deg} 50 50)`}
              />
            ))}
            <circle cx="50" cy="50" r="6" fill={running ? color : "#64748b"} />
          </g>
        </svg>
        <div className="absolute bottom-0 inset-x-0 text-center">
          <span
            className={`text-[10px] font-semibold px-1.5 py-0.5 rounded ${
              running ? "text-slate-900" : "text-slate-400 bg-slate-800"
            }`}
            style={running ? { background: color } : undefined}
          >
            {running
              ? (widget.binding?.trueLabel ?? "RUNNING")
              : (widget.binding?.falseLabel ?? "STOPPED")}
          </span>
        </div>
      </div>
    </Frame>
  );
}

// ----------------------------------------------------------------- Valve

/** Açık / Kapalı / Arıza durumlu kontrol vanası. */
export function ValveWidget({ widget }: WidgetProps) {
  const { value, stale } = useWidgetValue(widget);
  const v = value ?? 0;

  // 0 = kapalı, 1 = açık, 2+ = arıza (states ile özelleştirilebilir)
  const states = widget.binding?.states;
  const matched = states?.find((s) => Math.abs(s.value - v) < 0.5);

  const state = matched
    ? { label: matched.label, color: matched.color }
    : v >= 2
      ? { label: "FAULT", color: "#ef4444" }
      : v >= 1
        ? { label: "OPEN", color: "#22c55e" }
        : { label: "CLOSED", color: "#64748b" };

  const isOpen = state.label.toUpperCase() === "OPEN";

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="relative w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 100 70" className="h-full w-auto">
          {/* boru */}
          <rect x="0" y="30" width="100" height="10" fill="#334155" />
          {/* vana gövdesi (yuva) */}
          <circle cx="50" cy="35" r="17" fill="#0f172a" stroke="#475569" strokeWidth="1.5" />
          {/* disk — GEOMETRİK aç/kapa: kapalı=dikey (akışı keser), açık=yatay
              (akışla hizalı). 90° dönüş yumuşak geçişle animasyonlanır. */}
          <g
            style={{
              transform: `rotate(${isOpen ? 90 : 0}deg)`,
              transformOrigin: "50px 35px",
              transition: "transform 500ms ease",
            }}
          >
            <ellipse
              cx="50" cy="35" rx="4.5" ry="15"
              fill={state.color} stroke="#0f172a" strokeWidth="1"
              style={{ transition: "fill 300ms" }}
            />
          </g>
          {/* aktüatör */}
          <rect x="44" y="2" width="12" height="12" rx="2" fill="#475569" />
          <line x1="50" y1="14" x2="50" y2="18" stroke="#64748b" strokeWidth="3" />
          {/* akış göstergesi (yalnızca açıkken) */}
          {isOpen && (
            <g opacity="0.85">
              <polygon points="8,35 16,31 16,39" fill="#22d3ee">
                <animate attributeName="opacity" values="0.2;1;0.2" dur="1.2s" repeatCount="indefinite" />
              </polygon>
              <polygon points="84,35 92,31 92,39" fill="#22d3ee">
                <animate attributeName="opacity" values="0.2;1;0.2" dur="1.2s" begin="0.4s" repeatCount="indefinite" />
              </polygon>
            </g>
          )}
        </svg>
        <div className="absolute bottom-0 inset-x-0 text-center">
          <span
            className="text-[10px] font-semibold px-1.5 py-0.5 rounded text-slate-900"
            style={{ background: state.color }}
          >
            {state.label}
          </span>
        </div>
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------------ Pipe

/**
 * Boru / akış bağlayıcısı — bağlı etiket sıfırdan farklıysa akış (kayan kesikli
 * çizgi) canlanır; işaret (negatif) akış yönünü ters çevirir. Sıfır = durgun/gri.
 */
export function PipeWidget({ widget }: WidgetProps) {
  const { value, stale } = useWidgetValue(widget);
  const v = value ?? 0;
  const flowing = Math.abs(v) > 1e-6;
  const reverse = v < 0;
  const color = flowing ? widget.color ?? "#22d3ee" : "#475569";

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 160 40" className="w-full h-auto" preserveAspectRatio="none">
          <rect x="0" y="12" width="160" height="16" rx="8" fill="#1e293b" stroke="#334155" strokeWidth="1.5" />
          {flowing && (
            <line
              x1="6" y1="20" x2="154" y2="20"
              stroke={color} strokeWidth="6" strokeLinecap="round"
              strokeDasharray="12 10" opacity="0.9"
            >
              <animate
                attributeName="stroke-dashoffset"
                from="0" to={reverse ? "22" : "-22"}
                dur="0.8s" repeatCount="indefinite"
              />
            </line>
          )}
          <polygon
            points={reverse ? "12,20 26,12 26,28" : "148,20 134,12 134,28"}
            fill={color}
            style={{ transition: "fill 300ms" }}
          />
        </svg>
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------------ Motor

/** Elektrik motoru — çalışırken (değer ≠ 0) rotor döner; durunca gri. */
export function MotorWidget({ widget }: WidgetProps) {
  const { value, stale } = useWidgetValue(widget);
  const running = (value ?? 0) !== 0;
  const animate = widget.binding?.booleanAnimate !== false && running;
  const color = running ? widget.color ?? "#22c55e" : "#64748b";

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="relative w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 100 90" className="h-full w-auto">
          {/* gövde + terminal kutusu + şaft */}
          <rect x="16" y="24" width="54" height="46" rx="4" fill="#1e293b" stroke={color} strokeWidth="2" style={{ transition: "stroke 300ms" }} />
          <rect x="34" y="15" width="20" height="10" rx="2" fill="#334155" />
          <rect x="70" y="42" width="16" height="8" fill="#475569" />
          {/* rotor — çalışırken döner */}
          <g style={animate ? { transformOrigin: "43px 47px", animation: "edge-spin 0.9s linear infinite" } : undefined}>
            <circle cx="43" cy="47" r="13" fill="none" stroke={color} strokeWidth="2.5" style={{ transition: "stroke 300ms" }} />
            <line x1="43" y1="34" x2="43" y2="60" stroke={color} strokeWidth="2.5" />
            <line x1="30" y1="47" x2="56" y2="47" stroke={color} strokeWidth="2.5" />
          </g>
        </svg>
        <div className="absolute bottom-0 inset-x-0 text-center">
          <span className="text-[10px] font-semibold px-1.5 py-0.5 rounded text-slate-900" style={{ background: color }}>
            {running ? "RUNNING" : "STOPPED"}
          </span>
        </div>
      </div>
    </Frame>
  );
}

// ---------------------------------------------------------------- Conveyor

/** Konveyör bandı — çalışırken (değer ≠ 0) bant ve makaralar hareket eder. */
export function ConveyorWidget({ widget }: WidgetProps) {
  const { value, stale } = useWidgetValue(widget);
  const running = (value ?? 0) !== 0;
  const color = running ? widget.color ?? "#22d3ee" : "#475569";

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 160 60" className="w-full h-auto" preserveAspectRatio="xMidYMid meet">
          {/* bant yüzeyleri */}
          <line x1="16" y1="18" x2="144" y2="18" stroke="#334155" strokeWidth="3" />
          <line x1="16" y1="42" x2="144" y2="42" stroke="#334155" strokeWidth="3" />
          {/* hareketli bant (kayan kesikli çizgi) */}
          {running && (
            <>
              <line x1="16" y1="18" x2="144" y2="18" stroke={color} strokeWidth="4" strokeDasharray="14 10" strokeLinecap="round">
                <animate attributeName="stroke-dashoffset" from="0" to="-24" dur="0.9s" repeatCount="indefinite" />
              </line>
              <line x1="16" y1="42" x2="144" y2="42" stroke={color} strokeWidth="4" strokeDasharray="14 10" strokeLinecap="round">
                <animate attributeName="stroke-dashoffset" from="0" to="24" dur="0.9s" repeatCount="indefinite" />
              </line>
            </>
          )}
          {/* makaralar — çalışırken döner */}
          {[16, 144].map((cx) => (
            <g key={cx} style={running ? { transformOrigin: `${cx}px 30px`, animation: "edge-spin 1.4s linear infinite" } : undefined}>
              <circle cx={cx} cy="30" r="12" fill="#1e293b" stroke={color} strokeWidth="2" style={{ transition: "stroke 300ms" }} />
              <line x1={cx} y1="20" x2={cx} y2="40" stroke={color} strokeWidth="1.5" />
              <line x1={cx - 10} y1="30" x2={cx + 10} y2="30" stroke={color} strokeWidth="1.5" />
            </g>
          ))}
        </svg>
      </div>
    </Frame>
  );
}

// ----------------------------------------------------------------- Gauge

/** 240° yaylı dijital gösterge (dial ile aynı bileşen). */
export function GaugeWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const b = widget.binding ?? {};
  const pct = normalize(value ?? 0, b.min ?? 0, b.max ?? 100);

  // 240° yay: -210° → +30°
  const startAngle = -210;
  const sweep = 240;
  const radius = 38;
  const cx = 50;
  const cy = 50;

  const polar = (angleDeg: number) => {
    const rad = (angleDeg * Math.PI) / 180;
    return { x: cx + radius * Math.cos(rad), y: cy + radius * Math.sin(rad) };
  };

  const arcPath = (fromPct: number, toPct: number) => {
    const a0 = startAngle + sweep * fromPct;
    const a1 = startAngle + sweep * toPct;
    const p0 = polar(a0);
    const p1 = polar(a1);
    const large = a1 - a0 > 180 ? 1 : 0;
    return `M ${p0.x} ${p0.y} A ${radius} ${radius} 0 ${large} 1 ${p1.x} ${p1.y}`;
  };

  const needle = polar(startAngle + sweep * pct);

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="relative w-full h-full flex items-center justify-center">
        <svg viewBox="0 0 100 100" className="h-full w-auto">
          <path d={arcPath(0, 1)} fill="none" stroke="#1e293b" strokeWidth="9" strokeLinecap="round" />
          {pct > 0.001 && (
            <path
              d={arcPath(0, pct)}
              fill="none"
              stroke={color}
              strokeWidth="9"
              strokeLinecap="round"
              style={{ transition: "stroke 300ms" }}
            />
          )}
          <line
            x1={cx} y1={cy} x2={needle.x} y2={needle.y}
            stroke="#e2e8f0" strokeWidth="2.5" strokeLinecap="round"
            style={{ transition: "x2 400ms ease-out, y2 400ms ease-out" }}
          />
          <circle cx={cx} cy={cy} r="4" fill="#e2e8f0" />
        </svg>
        <div className="absolute inset-0 flex items-end justify-center pb-1 pointer-events-none">
          <div className="text-center">
            <div className="text-base font-bold text-white">
              {formatValue(value, b.decimals ?? 1)}
              <span className="text-[10px] ml-0.5 text-slate-300">{b.unit}</span>
            </div>
          </div>
        </div>
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------- Indicator

/** Dairesel durum lambası. */
export function IndicatorWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const on = (value ?? 0) !== 0;

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="flex flex-col items-center gap-1.5">
        <div
          className="rounded-full border-2 border-slate-700"
          style={{
            width: 46,
            height: 46,
            background: on ? color : "#1e293b",
            boxShadow: on ? `0 0 16px ${color}` : "none",
            transition: "background 300ms, box-shadow 300ms",
          }}
        />
        <span className="text-[10px] text-slate-300 font-medium">
          {on
            ? (widget.binding?.trueLabel ?? "ON")
            : (widget.binding?.falseLabel ?? "OFF")}
        </span>
      </div>
    </Frame>
  );
}

// ---------------------------------------------------------------- Toggle

/**
 * Durum anahtarı. SALT OKUNUR göstergedir: bu sürümde OPC UA yazma
 * (komut gönderme) desteklenmediğinden operatör tıklaması PLC'ye gitmez.
 */
export function ToggleWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const on = (value ?? 0) !== 0;

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="flex items-center gap-2">
        <div
          className="relative rounded-full border border-slate-600 transition-colors"
          style={{ width: 52, height: 28, background: on ? color : "#334155" }}
        >
          <div
            className="absolute top-[3px] rounded-full bg-white shadow"
            style={{
              width: 20,
              height: 20,
              left: on ? 28 : 4,
              transition: "left 250ms ease-out",
            }}
          />
        </div>
        <span className="text-xs text-slate-300 font-medium">
          {on
            ? (widget.binding?.trueLabel ?? "ON")
            : (widget.binding?.falseLabel ?? "OFF")}
        </span>
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------ MultiState

/** Değeri metin durumuna eşleyen çok durumlu etiket. */
export function MultiStateWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const v = value ?? 0;

  const match = widget.binding?.states?.find((s) => Math.abs(s.value - v) < 0.5);
  const label = match?.label ?? formatValue(v, widget.binding?.decimals ?? 0);
  const bg = match?.color ?? color;

  return (
    <Frame title={widget.title} stale={stale}>
      <div
        className="px-3 py-1.5 rounded-md font-semibold text-sm text-slate-900 truncate max-w-full"
        style={{ background: bg, transition: "background 300ms" }}
        title={label}
      >
        {label}
      </div>
    </Frame>
  );
}

// ------------------------------------------------------------ ValueLabel

/** Büyük sayısal değer göstergesi. */
export function ValueLabelWidget({ widget }: WidgetProps) {
  const { value, color, stale } = useWidgetValue(widget);
  const b = widget.binding ?? {};

  return (
    <Frame title={widget.title} stale={stale}>
      <div className="text-center leading-none">
        <span className="text-3xl font-bold tabular-nums" style={{ color }}>
          {formatValue(value, b.decimals ?? 1)}
        </span>
        {b.unit && <span className="text-sm ml-1 text-slate-400">{b.unit}</span>}
      </div>
    </Frame>
  );
}
