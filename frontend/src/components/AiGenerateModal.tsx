// =====================================================
// EdgeGateway — "Create with AI" üretim penceresi
//
// Etiket topolojisini backend'e gönderir; backend DeepSeek'i (yapılandırılmışsa)
// veya kural tabanlı motoru kullanarak çok sayfalı düzen üretir ve SQLite'a yazar.
// =====================================================

import { useCallback, useEffect, useRef, useState } from "react";
import {
  Sparkles, Rocket, X, Check, Loader2, AlertTriangle, Cpu, Layers, Info,
} from "lucide-react";
import {
  generateScadaWithAi, generateDashboardWithAi, getAiStatus,
  type AiGenerateResponse, type AiStatus, type LayoutType,
  LAYOUT_TYPES,
} from "@/api/scada";

type Step = "idle" | "running" | "done" | "error";

const FOCUS_OPTIONS = [
  { value: "complete", label: "Complete Plant Overview", hint: "Every enabled tag — 0 omitted, split across pages" },
  { value: "critical", label: "Critical Process Only", hint: "Physical equipment: tanks, pumps, valves, key instruments" },
  { value: "analytics", label: "Power & Analytics", hint: "Energy meters, power metrics, calculated & KPI/trend tags" },
] as const;

const PAGE_OPTIONS = [
  { value: "auto", label: "Auto (Recommended)", hint: "Split into logically named pages when over ~9-10 widgets" },
  { value: "single", label: "Single Screen", hint: "One canvas, clustered by subsystem, zero overflow" },
  { value: "multipage", label: "Multi-Page Flow", hint: "Sequential process pages (up to 3)" },
] as const;

/** İlerleme adımları — kullanıcıya ne olduğunu dürüstçe gösterir. */
const STEPS = [
  "Extracting plant OPC UA tag topology…",
  "Analyzing process equipment & KPIs…",
  "Auto-binding visual components to live telemetry…",
  "Rendering multi-page layout canvas…",
];

interface Props {
  layoutType: LayoutType;
  onClose: () => void;
  /** Üretim tamamlandığında — tasarımcı düzen listesini yeniler. */
  onGenerated: (result: AiGenerateResponse) => void;
}

export default function AiGenerateModal({ layoutType, onClose, onGenerated }: Props) {
  const isScada = layoutType === LAYOUT_TYPES.ScadaProcess;

  const [focusMode, setFocusMode] = useState<string>("complete");
  const [pageTarget, setPageTarget] = useState<string>("auto");

  const [step, setStep] = useState<Step>("idle");
  const [activeStep, setActiveStep] = useState(0);
  const [result, setResult] = useState<AiGenerateResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [status, setStatus] = useState<AiStatus | null>(null);

  const stepTimerRef = useRef<ReturnType<typeof setInterval> | null>(null);

  // Motor durumunu göster: kullanıcı LLM mi kural motoru mu kullanıldığını bilmeli.
  useEffect(() => {
    getAiStatus().then(setStatus).catch(() => setStatus(null));
  }, []);

  useEffect(() => {
    return () => {
      if (stepTimerRef.current) clearInterval(stepTimerRef.current);
    };
  }, []);

  const launch = useCallback(async () => {
    setStep("running");
    setActiveStep(0);
    setError(null);
    setResult(null);

    // Adımlar görsel geri bildirimdir; gerçek iş tek bir backend çağrısıdır.
    stepTimerRef.current = setInterval(() => {
      setActiveStep((s) => Math.min(s + 1, STEPS.length - 2));
    }, 700);

    try {
      const generate = isScada ? generateScadaWithAi : generateDashboardWithAi;
      const res = await generate({ focusMode, pageTarget, persist: true, replaceExisting: true });

      if (stepTimerRef.current) clearInterval(stepTimerRef.current);
      setActiveStep(STEPS.length - 1);

      if (res.widgetsPlaced === 0) {
        setError(res.notice ?? "Üretilecek uygun etiket bulunamadı.");
        setStep("error");
        return;
      }

      setResult(res);
      setStep("done");
      onGenerated(res);
    } catch (e) {
      if (stepTimerRef.current) clearInterval(stepTimerRef.current);
      setError(e instanceof Error ? e.message : "AI üretimi başarısız");
      setStep("error");
    }
  }, [isScada, focusMode, pageTarget, onGenerated]);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4">
      <div className="bg-slate-900 border border-slate-700 rounded-xl w-full max-w-lg shadow-2xl overflow-hidden">
        {/* başlık */}
        <div className="flex items-center justify-between px-5 py-3 border-b border-slate-800 bg-gradient-to-r from-cyan-950/60 to-slate-900">
          <h3 className="text-sm font-bold text-white flex items-center gap-2">
            <Sparkles size={16} className="text-cyan-400" />
            {isScada ? "Create SCADA with AI" : "Create Dashboard with AI"}
          </h3>
          <button
            onClick={onClose}
            disabled={step === "running"}
            className="text-slate-500 hover:text-white disabled:opacity-30"
          >
            <X size={16} />
          </button>
        </div>

        {/* ---------- seçenekler ---------- */}
        {step === "idle" && (
          <>
            <div className="p-5 space-y-4">
              <OptionGroup
                icon={<Cpu size={13} />}
                title="Focus Mode"
                options={FOCUS_OPTIONS}
                value={focusMode}
                onChange={setFocusMode}
              />
              <OptionGroup
                icon={<Layers size={13} />}
                title="Target Pages"
                options={PAGE_OPTIONS}
                value={pageTarget}
                onChange={setPageTarget}
              />

              {/* Hangi motorun kullanılacağını açıkça söyle. */}
              {status && (
                <div className="flex items-start gap-2 px-3 py-2 rounded bg-slate-950 border border-slate-800 text-[11px] text-slate-400">
                  <Info size={12} className="shrink-0 mt-0.5 text-slate-500" />
                  {status.llmConfigured ? (
                    <span>
                      DeepSeek is configured (<span className="font-mono text-cyan-400">{status.model}</span>).
                      If the model is unreachable or returns an invalid layout, the
                      rule-based engine takes over automatically.
                    </span>
                  ) : (
                    <span>
                      No <span className="font-mono">DEEPSEEK_API_KEY</span> configured — the
                      built-in rule-based layout engine will be used. It classifies tags by
                      name, unit and data type.
                    </span>
                  )}
                </div>
              )}

              <p className="text-[11px] text-amber-400/80 flex items-start gap-1.5">
                <AlertTriangle size={12} className="shrink-0 mt-0.5" />
                Existing AI-generated pages for this screen type will be replaced.
                Manually created screens are left untouched.
              </p>
            </div>

            <div className="px-5 py-3 border-t border-slate-800 flex justify-end gap-2">
              <button
                onClick={onClose}
                className="px-4 py-2 rounded text-xs bg-slate-800 text-slate-300 hover:bg-slate-700"
              >
                Cancel
              </button>
              <button
                onClick={launch}
                className="flex items-center gap-2 px-5 py-2 rounded text-xs font-semibold bg-cyan-600 text-white hover:bg-cyan-500"
              >
                <Rocket size={14} /> Launch AI Generation
              </button>
            </div>
          </>
        )}

        {/* ---------- ilerleme ---------- */}
        {step === "running" && (
          <div className="p-6 space-y-3">
            {STEPS.map((label, i) => {
              const done = i < activeStep;
              const active = i === activeStep;
              return (
                <div key={label} className="flex items-center gap-3 text-sm">
                  <span className="w-5 shrink-0 flex items-center justify-center">
                    {done ? (
                      <Check size={14} className="text-emerald-400" />
                    ) : active ? (
                      <Loader2 size={14} className="text-cyan-400 animate-spin" />
                    ) : (
                      <span className="w-1.5 h-1.5 rounded-full bg-slate-700" />
                    )}
                  </span>
                  <span
                    className={
                      done ? "text-slate-400" : active ? "text-white" : "text-slate-600"
                    }
                  >
                    {label}
                  </span>
                </div>
              );
            })}
          </div>
        )}

        {/* ---------- sonuç ---------- */}
        {step === "done" && result && (
          <>
            <div className="p-5 space-y-3">
              <div className="flex items-center gap-2 text-emerald-400">
                <Check size={18} />
                <span className="text-sm font-semibold">Layout generated</span>
              </div>

              <div className="grid grid-cols-3 gap-2 text-center">
                <Stat label="Pages" value={result.pages.length} />
                <Stat label="Widgets" value={result.widgetsPlaced} />
                <Stat label="Tags used" value={result.tagsConsidered} />
              </div>

              <div className="rounded border border-slate-800 bg-slate-950 divide-y divide-slate-800">
                {result.pages.map((p, i) => (
                  <div key={p.name} className="flex items-center justify-between px-3 py-2">
                    <span className="text-xs text-slate-300 truncate">
                      <span className="text-slate-600 mr-1.5">{i + 1}.</span>
                      {p.name}
                    </span>
                    <span className="text-[10px] text-slate-500 shrink-0 ml-2">
                      {p.widgets.length} widgets
                    </span>
                  </div>
                ))}
              </div>

              <div className="text-[11px] text-slate-500 space-y-1">
                <div>
                  Engine:{" "}
                  <span className={result.engine === "deepseek" ? "text-cyan-400" : "text-slate-400"}>
                    {result.engine === "deepseek"
                      ? `DeepSeek (${result.model})`
                      : "rule-based"}
                  </span>{" "}
                  · {result.elapsedMs} ms
                </div>
                {result.notice && <div className="text-amber-400/80">{result.notice}</div>}
                {result.warnings.slice(0, 3).map((w) => (
                  <div key={w} className="text-slate-600">• {w}</div>
                ))}
              </div>
            </div>

            <div className="px-5 py-3 border-t border-slate-800 flex justify-end">
              <button
                onClick={onClose}
                className="px-5 py-2 rounded text-xs font-semibold bg-cyan-600 text-white hover:bg-cyan-500"
              >
                Open Page 1
              </button>
            </div>
          </>
        )}

        {/* ---------- hata ---------- */}
        {step === "error" && (
          <>
            <div className="p-5 space-y-2">
              <div className="flex items-center gap-2 text-red-400">
                <AlertTriangle size={18} />
                <span className="text-sm font-semibold">Generation failed</span>
              </div>
              <p className="text-xs text-slate-400">{error}</p>
            </div>
            <div className="px-5 py-3 border-t border-slate-800 flex justify-end gap-2">
              <button
                onClick={onClose}
                className="px-4 py-2 rounded text-xs bg-slate-800 text-slate-300 hover:bg-slate-700"
              >
                Close
              </button>
              <button
                onClick={() => setStep("idle")}
                className="px-4 py-2 rounded text-xs bg-cyan-600 text-white hover:bg-cyan-500"
              >
                Try again
              </button>
            </div>
          </>
        )}
      </div>
    </div>
  );
}

// --------------------------------------------------------- alt bileşenler

function OptionGroup({
  icon, title, options, value, onChange,
}: {
  icon: React.ReactNode;
  title: string;
  options: readonly { value: string; label: string; hint: string }[];
  value: string;
  onChange: (v: string) => void;
}) {
  return (
    <div>
      <div className="text-[11px] uppercase tracking-wider text-slate-500 mb-1.5 flex items-center gap-1.5">
        {icon} {title}
      </div>
      <div className="space-y-1.5">
        {options.map((o) => {
          const active = value === o.value;
          return (
            <button
              key={o.value}
              onClick={() => onChange(o.value)}
              className={`w-full text-left px-3 py-2 rounded border transition-colors ${
                active
                  ? "border-cyan-600 bg-cyan-950/40"
                  : "border-slate-800 bg-slate-950 hover:border-slate-600"
              }`}
            >
              <div className={`text-xs font-medium ${active ? "text-cyan-200" : "text-slate-300"}`}>
                {o.label}
              </div>
              <div className="text-[10px] text-slate-500 mt-0.5">{o.hint}</div>
            </button>
          );
        })}
      </div>
    </div>
  );
}

function Stat({ label, value }: { label: string; value: number }) {
  return (
    <div className="rounded border border-slate-800 bg-slate-950 py-2">
      <div className="text-lg font-bold text-cyan-400">{value}</div>
      <div className="text-[10px] uppercase tracking-wider text-slate-600">{label}</div>
    </div>
  );
}
