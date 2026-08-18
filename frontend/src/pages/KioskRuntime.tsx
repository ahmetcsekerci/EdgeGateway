// =====================================================
// EdgeGateway — Kiosk / Saha Çalışma Zamanı Görünümü
//
// Tasarımcıdan TAMAMEN AYRI operasyonel ekran: ızgara yok, sürükleme yok,
// denetçi yok. Tek ekran sabitlenebilir veya birden çok ekran otomatik döner.
//
// KRİTİK: SignalR bağlantısı AppLayout'ta bir kez kurulur ve ekran geçişleri
// sırasında ASLA yeniden kurulmaz. Karusel yalnızca hangi widget'ların
// görüneceğini değiştirir; abonelikler (telemetryStore) korunur.
// =====================================================

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Maximize2,
  Minimize2,
  Play,
  Pause,
  ChevronLeft,
  ChevronRight,
  Settings2,
  Loader2,
  AlertTriangle,
  MonitorPlay,
  Save,
  Trash2,
  X,
  Check,
} from "lucide-react";
import {
  type LayoutType,
  type ScadaLayout,
  type KioskConfig,
  type KioskMode,
  getRuntimeLayouts,
  getRuntimeSnapshot,
  getKioskConfigs,
  saveKioskConfig,
  deleteKioskConfig,
} from "@/api/scada";
import { getTags } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import {
  parseLayout,
  type LayoutDocument,
} from "@/components/scada-widgets/types";
import {
  getWidgetDefinition,
  UnknownWidget,
} from "@/components/scada-widgets/registry";
import {
  ControlProvider,
  ControlConfirmModal,
  type PendingCommand,
} from "@/components/scada-widgets/ControlWidgets";
import { useTelemetryConnected } from "@/telemetry/useTelemetry";
import { telemetryStore } from "@/telemetry/TelemetryStore";
import { useAuth } from "@/auth/AuthContext";
import { resolveRuntimeDocument, snapshotTagValues, fitScale } from "@/scada/runtime";

// ── Kiosk Health Monitor ──────────────────────────────────────────────────
/** Tag'lerden gelen son güncellemenin üzerinden STALE_DURATION_THRESHOLD_MS geçmişse "stale" sayılır. */
const STALE_THRESHOLD_MS = 10_000; // 10 saniye

function useKioskHealth(widgetTagIds: string[]) {
  const connected = useTelemetryConnected();
  const [staleCount, setStaleCount] = useState(0);

  useEffect(() => {
    if (!connected || widgetTagIds.length === 0) {
      setStaleCount(0);
      return;
    }

    const check = () => {
      const now = Date.now();
      const stale = widgetTagIds.filter((id) => {
        const v = telemetryStore.getValue(id);
        if (!v || !v.timestamp) return true; // hiç gelmemiş → stale
        return now - new Date(v.timestamp).getTime() > STALE_THRESHOLD_MS;
      });
      setStaleCount(stale.length);
    };

    check();
    const timer = setInterval(check, 5000);
    return () => clearInterval(timer);
  }, [connected, widgetTagIds]);

  return { connected, staleCount, total: widgetTagIds.length };
}

/** Bağlantı + veri yeniliği durumunu gösteren 4-seviyeli LED. */
function HealthLED({ level }: { level: "off" | "green" | "amber" | "red" }) {
  const map = {
    off: "bg-slate-700",
    green: "bg-emerald-400 shadow-[0_0_6px_#34d399]",
    amber: "bg-amber-400 shadow-[0_0_6px_#fbbf24] animate-pulse",
    red: "bg-red-500 shadow-[0_0_6px_#ef4444] animate-pulse",
  } as const;

  return <span className={`inline-block w-2 h-2 rounded-full ${map[level]}`} />;
}

interface Props {
  /** Bu çalışma zamanı hangi ekran tipini gösterir. */
  layoutType: LayoutType;
}

export default function KioskRuntime({ layoutType }: Props) {
  // Etiket yazma (kontrol) yalnızca Operator+ için etkindir. Viewer rolünde
  // kontrol widget'ları salt-okuma olur (yazma penceresi açılmaz).
  const { hasRole } = useAuth();
  const canWrite = hasRole("operator");

  const [layouts, setLayouts] = useState<ScadaLayout[]>([]);
  const [configs, setConfigs] = useState<KioskConfig[]>([]);
  const [tags, setTags] = useState<TagDefinition[]>([]);

  const [mode, setMode] = useState<KioskMode>("single");
  const [selectedIds, setSelectedIds] = useState<string[]>([]);
  const [intervalSec, setIntervalSec] = useState(10);
  const [index, setIndex] = useState(0);
  const [paused, setPaused] = useState(false);

  const [fullscreen, setFullscreen] = useState(false);
  const [focusMode, setFocusMode] = useState(false);
  const [barVisible, setBarVisible] = useState(true);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  // SBO kontrol komutu
  const [pending, setPending] = useState<PendingCommand | null>(null);
  const [toast, setToast] = useState<{ ok: boolean; msg: string } | null>(null);

  const rootRef = useRef<HTMLDivElement>(null);
  const hideTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  // ------------------------------------------------------------- yükleme

  useEffect(() => {
    let cancelled = false;

    (async () => {
      setLoading(true);
      setError(null);
      try {
        const [ls, cfgs, tg] = await Promise.all([
          getRuntimeLayouts(layoutType),
          getKioskConfigs(layoutType),
          getTags().catch(() => [] as TagDefinition[]),
        ]);
        if (cancelled) return;

        const snapshots = await Promise.all(ls.map(l=>getRuntimeSnapshot(l.id)));
        snapshots.forEach(s=>telemetryStore.seed(snapshotTagValues(s)));
        setLayouts(ls.map((l,i)=>({...l,layoutJson:JSON.stringify(resolveRuntimeDocument(parseLayout(l.layoutJson),snapshots[i]))})));
        setConfigs(cfgs);
        setTags(tg);

        // Varsayılan profil varsa onu uygula, yoksa varsayılan ekranı göster.
        const def = cfgs.find((c) => c.isDefault) ?? cfgs[0];
        if (def) {
          applyConfig(def, ls);
        } else {
          const first = ls.find((l) => l.isDefault) ?? ls[0];
          setMode("single");
          setSelectedIds(first ? [first.id] : []);
        }
      } catch (e) {
        if (!cancelled)
          setError(e instanceof Error ? e.message : "Kiosk yüklenemedi");
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [layoutType]);

  const applyConfig = (cfg: KioskConfig, available: ScadaLayout[]) => {
    // Silinmiş ekranları ayıkla — profil bayat olabilir.
    const valid = cfg.layoutIds.filter((id) =>
      available.some((l) => l.id === id),
    );
    setMode(cfg.mode);
    setSelectedIds(valid);
    setIntervalSec(cfg.rotationIntervalSeconds);
    setIndex(0);
  };

  // ------------------------------------------------- karusel zamanlayıcı

  const activeLayouts = useMemo(
    () =>
      selectedIds
        .map((id) => layouts.find((l) => l.id === id))
        .filter((l): l is ScadaLayout => !!l),
    [selectedIds, layouts],
  );

  // Tüm aktif ekranlardaki widget etiketlerini topla.
  const widgetTagIds = useMemo(() => {
    const ids = new Set<string>();
    for (const layout of activeLayouts) {
      const doc = parseLayout(layout.layoutJson);
      for (const w of doc.widgets) {
        if (w.binding?.tagId) ids.add(w.binding.tagId);
        if (w.binding?.tagIds) for (const tid of w.binding.tagIds) ids.add(tid);
      }
    }
    return [...ids];
  }, [activeLayouts]);

  const {
    connected,
    staleCount,
    total: tagCount,
  } = useKioskHealth(widgetTagIds);

  const healthLevel: "off" | "green" | "amber" | "red" = !connected
    ? "off"
    : staleCount === 0
      ? "green"
      : staleCount < tagCount
        ? "amber"
        : "red";

  const healthLabel = !connected
    ? "OFFLINE"
    : staleCount === 0
      ? "LIVE"
      : `${staleCount}/${tagCount} stale`;

  useEffect(() => {
    if (mode !== "carousel" || paused || activeLayouts.length < 2) return;

    const ms = Math.max(2, intervalSec) * 1000;
    const timer = setInterval(() => {
      setIndex((i) => (i + 1) % activeLayouts.length);
    }, ms);

    return () => clearInterval(timer);
  }, [mode, paused, intervalSec, activeLayouts.length]);

  // Ekran listesi kısaldıysa indeksi sınırla.
  useEffect(() => {
    if (index >= activeLayouts.length) setIndex(0);
  }, [activeLayouts.length, index]);

  // ------------------------------------------------------------ tam ekran

  const toggleFullscreen = useCallback(async () => {
    try {
      if (!document.fullscreenElement) {
        await (rootRef.current ?? document.documentElement).requestFullscreen();
      } else {
        await document.exitFullscreen();
      }
    } catch (e) {
      console.warn("Tam ekran değiştirilemedi:", e);
    }
  }, []);

  useEffect(() => {
    const onChange = () => setFullscreen(!!document.fullscreenElement);
    document.addEventListener("fullscreenchange", onChange);
    return () => document.removeEventListener("fullscreenchange", onChange);
  }, []);

  // F11 tarayıcı tam ekranını ele geçir; F/Space/oklar operatör kısayolları.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const t = e.target as HTMLElement | null;
      if (t && ["INPUT", "TEXTAREA", "SELECT"].includes(t.tagName)) return;

      if (e.key === "F11" || e.key.toLowerCase() === "f") {
        e.preventDefault();
        void toggleFullscreen();
      } else if (e.key === " ") {
        e.preventDefault();
        setPaused((p) => !p);
      } else if (e.key === "ArrowRight") {
        setIndex((i) =>
          activeLayouts.length ? (i + 1) % activeLayouts.length : 0,
        );
      } else if (e.key === "ArrowLeft") {
        setIndex((i) =>
          activeLayouts.length
            ? (i - 1 + activeLayouts.length) % activeLayouts.length
            : 0,
        );
      } else if (e.key === "Escape" && !document.fullscreenElement) {
        if (settingsOpen) setSettingsOpen(false); else setFocusMode(false);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [toggleFullscreen, activeLayouts.length, settingsOpen]);

  // ------------------------------------------- otomatik gizlenen kontrol barı

  const showBar = useCallback(() => {
    setBarVisible(true);
    if (hideTimerRef.current) clearTimeout(hideTimerRef.current);
    // Ayar paneli açıkken barı gizleme.
    hideTimerRef.current = setTimeout(() => setBarVisible(false), 3000);
  }, []);

  useEffect(() => {
    if (settingsOpen) {
      setBarVisible(true);
      if (hideTimerRef.current) clearTimeout(hideTimerRef.current);
      return;
    }
    showBar();
    return () => {
      if (hideTimerRef.current) clearTimeout(hideTimerRef.current);
    };
  }, [settingsOpen, showBar]);

  // ---------------------------------------------------------------- kayıt

  const persistProfile = async (name: string, makeDefault: boolean) => {
    try {
      const saved = await saveKioskConfig({
        name,
        mode,
        layoutType,
        layoutIds: selectedIds,
        rotationIntervalSeconds: intervalSec,
        isDefault: makeDefault,
      });
      setConfigs(await getKioskConfigs(layoutType));
      setToast({ ok: true, msg: `Profil kaydedildi: ${saved.name}` });
    } catch (e) {
      setToast({
        ok: false,
        msg: e instanceof Error ? e.message : "Profil kaydedilemedi",
      });
    }
  };

  // --------------------------------------------------------------- render

  const current = activeLayouts[index];

  return (
    <div
      ref={rootRef}
      className={`bg-[#0b1220] overflow-hidden ${focusMode && !fullscreen ? "fixed inset-x-3 top-3 z-50 shadow-2xl ring-1 ring-cyan-700" : "relative w-full"}`}
      style={{
        height: fullscreen
          ? "calc(100vh - var(--edge-alarm-banner-height, 0px))"
          : focusMode
            ? "calc(100vh - 1.5rem - var(--edge-alarm-banner-height, 0px))"
            : "calc(100vh - 8rem - var(--edge-alarm-banner-height, 0px))",
        minHeight: 480,
      }}
      onMouseMove={showBar}
    >
      {/* ---------- otomatik gizlenen kontrol barı ---------- */}
      <div
        className={`absolute top-0 inset-x-0 z-30 transition-transform duration-300 ${
          barVisible ? "translate-y-0" : "-translate-y-full"
        }`}
      >
        <div className="flex items-center gap-2 flex-wrap px-3 py-2 bg-slate-950/90 backdrop-blur border-b border-slate-800">
          <MonitorPlay size={16} className="text-cyan-400 shrink-0" />
          <span className="text-xs font-semibold text-white truncate max-w-[220px]">
            {current?.name ?? "— ekran yok —"}
          </span>

          {mode === "carousel" && activeLayouts.length > 1 && (
            <span className="text-[10px] text-slate-400 font-mono">
              {index + 1}/{activeLayouts.length}
            </span>
          )}

          <span
            className={`text-[10px] flex items-center gap-1 ${
              healthLevel === "green"
                ? "text-emerald-400"
                : healthLevel === "off"
                  ? "text-slate-500"
                  : "text-amber-400"
            }`}
            title={`Telemetry: ${!connected ? "disconnected" : `connected, ${staleCount}/${tagCount} tags stale (>${STALE_THRESHOLD_MS / 1000}s)`}`}
          >
            <HealthLED level={healthLevel} />
            {healthLabel}
          </span>

          <div className="flex-1" />

          {/* profil seçici */}
          {configs.length > 0 && (
            <select
              onChange={(e) => {
                const cfg = configs.find((c) => c.id === e.target.value);
                if (cfg) applyConfig(cfg, layouts);
              }}
              className="px-2 py-1 rounded bg-slate-900 border border-slate-700 text-[11px] text-slate-200"
              defaultValue=""
            >
              <option value="">profil seç…</option>
              {configs.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.isDefault ? "★ " : ""}
                  {c.name} ({c.mode})
                </option>
              ))}
            </select>
          )}

          {mode === "carousel" && activeLayouts.length > 1 && (
            <>
              <IconBtn
                title="Önceki (←)"
                onClick={() =>
                  setIndex(
                    (i) =>
                      (i - 1 + activeLayouts.length) % activeLayouts.length,
                  )
                }
              >
                <ChevronLeft size={14} />
              </IconBtn>
              <IconBtn
                title={paused ? "Devam (Space)" : "Duraklat (Space)"}
                onClick={() => setPaused((p) => !p)}
              >
                {paused ? <Play size={14} /> : <Pause size={14} />}
              </IconBtn>
              <IconBtn
                title="Sonraki (→)"
                onClick={() => setIndex((i) => (i + 1) % activeLayouts.length)}
              >
                <ChevronRight size={14} />
              </IconBtn>
            </>
          )}

          <IconBtn
            title="Runtime preferences"
            onClick={() => setSettingsOpen((v) => !v)}
            active={settingsOpen}
          >
            <Settings2 size={14} />
          </IconBtn>
          <IconBtn title={focusMode ? "Exit Runtime Focus" : "Runtime Focus (hide application chrome)"} onClick={() => setFocusMode(v=>!v)} active={focusMode}>
            <MonitorPlay size={14}/>
          </IconBtn>
          <IconBtn title="Browser fullscreen (F11 / F)" onClick={toggleFullscreen}>
            {fullscreen ? <Minimize2 size={14} /> : <Maximize2 size={14} />}
          </IconBtn>
        </div>

        {settingsOpen && (
          <KioskSettings
            layouts={layouts}
            configs={configs}
            mode={mode}
            selectedIds={selectedIds}
            intervalSec={intervalSec}
            onMode={setMode}
            onSelected={setSelectedIds}
            onInterval={setIntervalSec}
            onSave={persistProfile}
            onDeleteConfig={async (id) => {
              await deleteKioskConfig(id);
              setConfigs(await getKioskConfigs(layoutType));
            }}
            onClose={() => setSettingsOpen(false)}
          />
        )}
      </div>

      {/* ---------- ekran alanı ---------- */}
      {loading ? (
        <Centered>
          <Loader2 size={20} className="animate-spin" /> Yükleniyor…
        </Centered>
      ) : error ? (
        <Centered>
          <AlertTriangle size={18} className="text-red-400" /> {error}
        </Centered>
      ) : activeLayouts.length === 0 ? (
        <Centered>
          <div className="text-center">
            <p>Gösterilecek ekran seçilmedi.</p>
            <button
              onClick={() => setSettingsOpen(true)}
              className="mt-3 px-4 py-2 rounded text-xs bg-cyan-600 text-white hover:bg-cyan-500"
            >
              Görüntü ayarlarını aç
            </button>
          </div>
        </Centered>
      ) : (
        <ControlProvider
          value={{ tags, interactive: canWrite, onRequestWrite: setPending }}
        >
          {/*
            TÜM ekranlar DOM'da kalır; yalnızca opacity değişir.
            Böylece geçişlerde widget'lar yeniden bağlanmaz (SignalR abonelikleri
            korunur) ve çapraz geçiş titremesiz olur.
          */}
          {activeLayouts.map((layout, i) => (
            <ScreenLayer
              key={layout.id}
              layout={layout}
              visible={i === index}
            />
          ))}
        </ControlProvider>
      )}

      {/* karusel ilerleme çubuğu */}
      {mode === "carousel" && activeLayouts.length > 1 && !paused && (
        <div className="absolute bottom-0 inset-x-0 h-0.5 bg-slate-800 z-20">
          <div
            key={`${index}-${intervalSec}`}
            className="h-full bg-cyan-500"
            style={{
              animation: `edge-kiosk-progress ${Math.max(2, intervalSec)}s linear forwards`,
            }}
          />
        </div>
      )}

      {/* SBO onay penceresi */}
      <ControlConfirmModal
        command={pending}
        onCancel={() => setPending(null)}
        onConfirmed={(r) => {
          setPending(null);
          setToast({ ok: r.success, msg: r.message });
        }}
      />

      {toast && <Toast toast={toast} onDone={() => setToast(null)} />}
    </div>
  );
}

// ------------------------------------------------------------- alt bileşenler

/** Tek bir ekranın widget katmanı. Görünmezken de monte kalır. */
function ScreenLayer({
  layout,
  visible,
}: {
  layout: ScadaLayout;
  visible: boolean;
}) {
  // layout_json yalnızca içerik değiştiğinde yeniden çözülür.
  const doc: LayoutDocument = useMemo(
    () => parseLayout(layout.layoutJson),
    [layout.layoutJson],
  );
  const canvas = doc.canvas ?? {};

  // Görünüm alanı ölçümü — ekran, tasarım tuvalini herhangi bir çözünürlükte
  // kaydırma çubuğu olmadan sığdırmak için ORANTILI olarak ölçeklenir (letterbox).
  const outerRef = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 0, h: 0 });
  useEffect(() => {
    const el = outerRef.current;
    if (!el) return;
    const ro = new ResizeObserver((entries) => {
      const cr = entries[0].contentRect;
      setSize({ w: cr.width, h: cr.height });
    });
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  // Tasarım tuvali boyutu = tüm widget'ları saran kutu, tabanı 1200×700 (AI/tasarımcı
  // varsayılan tuvali). Böylece elle taşan ekranlar dahi tamamen görünür kalır.
  const { designW, designH } = useMemo(() => {
    const pad = 40;
    let w = 1200, h = 700;
    for (const wd of doc.widgets) {
      w = Math.max(w, (wd.x ?? 0) + (wd.w ?? 0) + pad);
      h = Math.max(h, (wd.y ?? 0) + (wd.h ?? 0) + pad);
    }
    return { designW: w, designH: h };
  }, [doc.widgets]);

  const fitted = size.w > 0 && size.h > 0 ? fitScale(size.w,size.h,designW,designH) : {scale:1,offsetX:0,offsetY:0};
  const {scale,offsetX,offsetY}=fitted;

  return (
    <div
      ref={outerRef}
      className="absolute inset-0 overflow-hidden transition-opacity duration-500"
      style={{
        opacity: visible ? 1 : 0,
        pointerEvents: visible ? "auto" : "none",
        background: canvas.background ?? "#0b1220",
        backgroundImage: canvas.backgroundImage
          ? `url(${canvas.backgroundImage})`
          : undefined,
        backgroundSize: "cover",
        backgroundPosition: "center",
      }}
      aria-hidden={!visible}
    >
      {/* Ölçeklenen tasarım tuvali — widget'lar ve ızgara birlikte ölçeklenir. */}
      <div
        style={{
          position: "absolute",
          left: offsetX,
          top: offsetY,
          width: designW,
          height: designH,
          transform: `scale(${scale})`,
          transformOrigin: "top left",
        }}
      >
        {[...doc.widgets]
          .sort((a, b) => (a.z ?? 0) - (b.z ?? 0))
          .map((w) => {
            const def = getWidgetDefinition(w.type);
            const Component = def?.component;
            return (
              <div
                key={w.id}
                className="absolute"
                style={{
                  left: w.x,
                  top: w.y,
                  width: w.w,
                  height: w.h,
                  zIndex: w.z ?? 0,
                }}
              >
                {Component ? (
                  <Component widget={w} />
                ) : (
                  <UnknownWidget type={w.type} />
                )}
              </div>
            );
          })}
      </div>
    </div>
  );
}

function KioskSettings({
  layouts,
  configs,
  mode,
  selectedIds,
  intervalSec,
  onMode,
  onSelected,
  onInterval,
  onSave,
  onDeleteConfig,
  onClose,
}: {
  layouts: ScadaLayout[];
  configs: KioskConfig[];
  mode: KioskMode;
  selectedIds: string[];
  intervalSec: number;
  onMode: (m: KioskMode) => void;
  onSelected: (ids: string[]) => void;
  onInterval: (s: number) => void;
  onSave: (name: string, makeDefault: boolean) => void;
  onDeleteConfig: (id: string) => void;
  onClose: () => void;
}) {
  const [profileName, setProfileName] = useState("");
  const [makeDefault, setMakeDefault] = useState(true);

  const toggle = (id: string) => {
    if (mode === "single") {
      onSelected([id]);
      return;
    }
    onSelected(
      selectedIds.includes(id)
        ? selectedIds.filter((x) => x !== id)
        : [...selectedIds, id],
    );
  };

  return (
    <div className="bg-slate-950/95 backdrop-blur border-b border-slate-800 px-4 py-3 space-y-3 max-h-[65vh] overflow-y-auto">
      <div className="flex items-center justify-between">
        <h3 className="text-xs font-semibold text-white">Görüntü Ayarları</h3>
        <button onClick={onClose} className="text-slate-500 hover:text-white">
          <X size={14} />
        </button>
      </div>

      {/* mod */}
      <div className="flex items-center gap-2">
        <span className="text-[11px] text-slate-400 w-20">Mod</span>
        <div className="flex rounded overflow-hidden border border-slate-700">
          {(["single", "carousel"] as KioskMode[]).map((m) => (
            <button
              key={m}
              onClick={() => {
                onMode(m);
                if (m === "single" && selectedIds.length > 1)
                  onSelected([selectedIds[0]]);
              }}
              className={`px-3 py-1 text-[11px] ${
                mode === m
                  ? "bg-cyan-600 text-white"
                  : "bg-slate-900 text-slate-400 hover:text-slate-200"
              }`}
            >
              {m === "single" ? "Tek ekran" : "Karusel"}
            </button>
          ))}
        </div>
      </div>

      {/* dönüş süresi */}
      {mode === "carousel" && (
        <div className="flex items-center gap-2">
          <span className="text-[11px] text-slate-400 w-20">Süre</span>
          <div className="flex gap-1">
            {[5, 10, 15, 30, 60].map((s) => (
              <button
                key={s}
                onClick={() => onInterval(s)}
                className={`px-2 py-1 rounded text-[11px] ${
                  intervalSec === s
                    ? "bg-cyan-600 text-white"
                    : "bg-slate-900 text-slate-400 hover:text-slate-200"
                }`}
              >
                {s}s
              </button>
            ))}
          </div>
          <input
            type="number"
            min={2}
            max={3600}
            value={intervalSec}
            onChange={(e) =>
              onInterval(Math.max(2, Number(e.target.value) || 10))
            }
            className="w-16 px-2 py-1 rounded bg-slate-900 border border-slate-700 text-[11px] text-slate-200"
          />
          <span className="text-[10px] text-slate-500">saniye</span>
        </div>
      )}

      {/* ekran seçimi */}
      <div>
        <span className="text-[11px] text-slate-400">
          Ekranlar ({selectedIds.length} seçili)
          {mode === "carousel" && selectedIds.length < 2 && (
            <span className="text-amber-400 ml-2">
              karusel için en az 2 ekran gerekir
            </span>
          )}
        </span>
        <div className="mt-1 grid grid-cols-2 sm:grid-cols-3 gap-1.5">
          {layouts.map((l) => {
            const active = selectedIds.includes(l.id);
            const order = selectedIds.indexOf(l.id);
            return (
              <button
                key={l.id}
                onClick={() => toggle(l.id)}
                className={`flex items-center gap-1.5 px-2 py-1.5 rounded border text-left text-[11px] ${
                  active
                    ? "border-cyan-600 bg-cyan-950/40 text-cyan-200"
                    : "border-slate-800 bg-slate-900 text-slate-400 hover:border-slate-600"
                }`}
              >
                {active && mode === "carousel" && (
                  <span className="w-4 h-4 rounded-full bg-cyan-600 text-white text-[9px] flex items-center justify-center shrink-0">
                    {order + 1}
                  </span>
                )}
                <span className="truncate">{l.name}</span>
              </button>
            );
          })}
          {layouts.length === 0 && (
            <p className="text-[11px] text-slate-600 col-span-full">
              Bu kategoride kayıtlı ekran yok — önce tasarımcıda ekran
              oluşturun.
            </p>
          )}
        </div>
      </div>

      {/* profil kaydet */}
      <div className="flex items-end gap-2 flex-wrap pt-1 border-t border-slate-800">
        <label className="text-[11px] text-slate-400">
          Profil adı
          <input
            value={profileName}
            onChange={(e) => setProfileName(e.target.value)}
            placeholder="Üretim Hattı 1"
            className="mt-0.5 block w-44 px-2 py-1 rounded bg-slate-900 border border-slate-700 text-[11px] text-slate-200"
          />
        </label>
        <label className="flex items-center gap-1.5 text-[11px] text-slate-400 pb-1.5">
          <input
            type="checkbox"
            checked={makeDefault}
            onChange={(e) => setMakeDefault(e.target.checked)}
            className="rounded bg-slate-800 border-slate-600 accent-cyan-500"
          />
          varsayılan yap
        </label>
        <button
          onClick={() =>
            profileName.trim() && onSave(profileName.trim(), makeDefault)
          }
          disabled={!profileName.trim() || selectedIds.length === 0}
          className="flex items-center gap-1.5 px-3 py-1.5 rounded text-[11px] bg-cyan-600 text-white hover:bg-cyan-500 disabled:opacity-40"
        >
          <Save size={12} /> Profili kaydet
        </button>
      </div>

      {/* kayıtlı profiller */}
      {configs.length > 0 && (
        <div className="flex flex-wrap gap-1.5">
          {configs.map((c) => (
            <span
              key={c.id}
              className="flex items-center gap-1 px-2 py-1 rounded bg-slate-900 border border-slate-800 text-[10px] text-slate-300"
            >
              {c.isDefault && "★ "}
              {c.name}
              <span className="text-slate-600">
                (
                {c.mode === "carousel"
                  ? `${c.layoutIds.length}×${c.rotationIntervalSeconds}s`
                  : "tek"}
                )
              </span>
              <button
                onClick={() => onDeleteConfig(c.id)}
                className="text-slate-600 hover:text-red-400"
              >
                <Trash2 size={10} />
              </button>
            </span>
          ))}
        </div>
      )}
    </div>
  );
}

function IconBtn({
  children,
  onClick,
  title,
  active,
}: {
  children: React.ReactNode;
  onClick: () => void;
  title: string;
  active?: boolean;
}) {
  return (
    <button
      title={title}
      onClick={onClick}
      className={`p-1.5 rounded border border-slate-700 ${
        active
          ? "bg-cyan-600 text-white"
          : "bg-slate-900 text-slate-300 hover:bg-slate-800"
      }`}
    >
      {children}
    </button>
  );
}

function Centered({ children }: { children: React.ReactNode }) {
  return (
    <div className="absolute inset-0 flex items-center justify-center gap-2 text-sm text-slate-500">
      {children}
    </div>
  );
}

function Toast({
  toast,
  onDone,
}: {
  toast: { ok: boolean; msg: string };
  onDone: () => void;
}) {
  useEffect(() => {
    const t = setTimeout(onDone, 4000);
    return () => clearTimeout(t);
  }, [onDone]);

  return (
    <div
      className={`absolute bottom-4 left-1/2 -translate-x-1/2 z-40 px-4 py-2 rounded-lg border text-xs flex items-center gap-2 shadow-xl ${
        toast.ok
          ? "bg-emerald-950/90 border-emerald-700 text-emerald-200"
          : "bg-red-950/90 border-red-700 text-red-200"
      }`}
    >
      {toast.ok ? <Check size={14} /> : <AlertTriangle size={14} />}
      {toast.msg}
    </div>
  );
}
