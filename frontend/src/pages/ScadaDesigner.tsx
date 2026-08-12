// =====================================================
// EdgeGateway — SCADA / HMI tasarım stüdyosu
//
// Tek sayfa hem SCADA süreç ekranlarını hem yönetici panolarını yönetir:
//   • Üst çubuk: ekran tipi sekmeleri + düzen seçici + Tasarım/Çalışma modu
//   • Sol: bileşen paleti (yalnızca tasarım modunda)
//   • Orta: sürükle-bırak tuvali
//   • Sağ: özellik/bağlama denetçisi (yalnızca tasarım modunda)
// =====================================================

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Save, Plus, Copy, Trash2, Star, Play, Pencil, Loader2, AlertTriangle, Check, Sparkles,
  Undo2, Redo2,
} from "lucide-react";
import {
  LAYOUT_TYPES, type LayoutType, type ScadaLayout,
  getLayouts, saveLayout, deleteLayout, setDefaultLayout,
  saveScadaDraft,validateScada,publishScada,
} from "@/api/scada";
import { getTags } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import { useAuth } from "@/auth/AuthContext";
import DesignerCanvas from "@/components/designer/Canvas";
import { ControlProvider } from "@/components/scada-widgets/ControlWidgets";
import Palette from "@/components/designer/Palette";
import Inspector from "@/components/designer/Inspector";
import LayersPanel from "@/components/designer/LayersPanel";
import TemplatesPanel from "@/components/designer/TemplatesPanel";
import {align,distribute,group,ungroup,reorder,duplicate} from "@/components/designer/editorOperations";
import AiGenerateModal from "@/components/AiGenerateModal";
import {
  createWidget, parseLayout, serializeLayout,
  type CanvasSettings, type WidgetModel, type WidgetType,
} from "@/components/scada-widgets/types";

interface DesignerProps {
  /** Sabit ekran tipi. Verilirse tip sekmeleri gizlenir (ayrı tasarımcı sayfaları). */
  fixedType?: LayoutType;
}

export default function ScadaDesigner({ fixedType }: DesignerProps = {}) {
  // Düzen düzenleme yalnızca Admin'e açıktır (backend de /api/layouts'u Admin ile
  // kısıtlar). Yetkisiz roller yalnızca görüntüler; kaydetme/oluşturma gizlenir.
  const { hasRole } = useAuth();
  const canEditLayouts = hasRole("admin");

  const [layoutType, setLayoutType] = useState<LayoutType>(
    fixedType ?? LAYOUT_TYPES.ScadaProcess,
  );
  const [layouts, setLayouts] = useState<ScadaLayout[]>([]);
  const [activeId, setActiveId] = useState<string | null>(null);

  const [widgets, setWidgets] = useState<WidgetModel[]>([]);
  const [canvas, setCanvas] = useState<CanvasSettings>({});
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedIds,setSelectedIds]=useState<string[]>([]);
  const [validation,setValidation]=useState<string>("Draft not validated");
  const clipboardRef=useRef<WidgetModel[]>([]);

  // ---- Geri al / yinele (undo/redo) — anlık görüntü (snapshot) geçmişi ----
  // Komut deseni yerine tek-dizi durumuna daha uygun olan durum-anlık-görüntü
  // modeli kullanılır: sürükleme patlamaları debounce ile tek bir kayda toplanır.
  const pastRef = useRef<WidgetModel[][]>([]);
  const futureRef = useRef<WidgetModel[][]>([]);
  const preBurstRef = useRef<WidgetModel[]>([]);       // patlama öncesi oturmuş durum
  const applyingHistRef = useRef(false);               // undo/redo uygularken kaydı bastır
  const histTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const widgetsRef = useRef<WidgetModel[]>([]);
  widgetsRef.current = widgets;
  const [histVersion, setHistVersion] = useState(0);
  const MAX_HISTORY = 50;

  const [designMode, setDesignMode] = useState(true);
  const [dirty, setDirty] = useState(false);
  const [saving, setSaving] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [savedAt, setSavedAt] = useState<string | null>(null);

  const [tags, setTags] = useState<TagDefinition[]>([]);

  // "Create with AI" penceresi.
  const [aiOpen, setAiOpen] = useState(false);

  // Düzen değiştirilirken "dirty" bayrağının tetiklenmesini engellemek için.
  const loadingLayoutRef = useRef(false);

  // ---------------------------------------------------------------- yükleme

  const loadLayouts = useCallback(
    async (type: LayoutType, preferId?: string) => {
      setLoading(true);
      setError(null);
      try {
        const list = await getLayouts(type);
        setLayouts(list);

        const next =
          list.find((l) => l.id === preferId) ??
          list.find((l) => l.isDefault) ??
          list[0];

        if (next) {
          openLayout(next);
        } else {
          loadingLayoutRef.current = true;
          resetHistory([]);
          setActiveId(null);
          setWidgets([]);
          setCanvas({});
          setDirty(false);
        }
      } catch (e) {
        setError(e instanceof Error ? e.message : "Düzenler yüklenemedi");
      } finally {
        setLoading(false);
      }
    },
    [],
  );

  /** Geçmişi (undo/redo) verilen tabana sıfırlar — düzen yükleme/kaydetme sonrası. */
  const resetHistory = (base: WidgetModel[]) => {
    if (histTimerRef.current) { clearTimeout(histTimerRef.current); histTimerRef.current = null; }
    pastRef.current = [];
    futureRef.current = [];
    preBurstRef.current = base;
    applyingHistRef.current = true; // yükleme kaydı geçmişe alınmasın
    setHistVersion((v) => v + 1);
  };

  const openLayout = (layout: ScadaLayout) => {
    loadingLayoutRef.current = true;
    const doc = parseLayout(layout.layoutJson);
    resetHistory(doc.widgets);
    setActiveId(layout.id);
    setWidgets(doc.widgets);
    setCanvas(doc.canvas ?? {});
    setSelectedId(null);
    setSelectedIds([]);
    setDirty(false);
  };

  useEffect(() => {
    loadLayouts(layoutType);
  }, [layoutType, loadLayouts]);

  useEffect(() => {
    getTags()
      .then(setTags)
      .catch(() => setTags([]));
  }, []);

  // Düzen yüklendikten sonraki ilk değişimde dirty bayrağını serbest bırak.
  useEffect(() => {
    if (loadingLayoutRef.current) {
      loadingLayoutRef.current = false;
      return;
    }
    setDirty(true);
  }, [widgets, canvas]);

  // Widget değişimlerini debounce ile (350ms) geçmişe kaydet — sürükleme/boyutlandırma
  // patlamaları tek bir geri-al adımına toplanır.
  useEffect(() => {
    if (applyingHistRef.current) {
      applyingHistRef.current = false;
      preBurstRef.current = widgets;
      return;
    }
    if (histTimerRef.current) clearTimeout(histTimerRef.current);
    histTimerRef.current = setTimeout(() => {
      const before = preBurstRef.current;
      const after = widgetsRef.current;
      if (JSON.stringify(before) !== JSON.stringify(after)) {
        pastRef.current.push(before);
        if (pastRef.current.length > MAX_HISTORY) pastRef.current.shift();
        futureRef.current = [];
        preBurstRef.current = after;
        setHistVersion((v) => v + 1);
      }
      histTimerRef.current = null;
    }, 350);
  }, [widgets]);

  const undo = useCallback(() => {
    // Bekleyen (henüz kaydedilmemiş) patlama varsa önce onu kaydet.
    if (histTimerRef.current) { clearTimeout(histTimerRef.current); histTimerRef.current = null; }
    const cur = widgetsRef.current;
    if (JSON.stringify(cur) !== JSON.stringify(preBurstRef.current)) {
      pastRef.current.push(preBurstRef.current);
      if (pastRef.current.length > MAX_HISTORY) pastRef.current.shift();
      futureRef.current = [];
      preBurstRef.current = cur;
    }
    const prev = pastRef.current.pop();
    if (prev === undefined) { setHistVersion((v) => v + 1); return; }
    futureRef.current.push(cur);
    applyingHistRef.current = true;
    preBurstRef.current = prev;
    setSelectedId(null);
    setWidgets(prev);
    setHistVersion((v) => v + 1);
  }, []);

  const redo = useCallback(() => {
    const next = futureRef.current.pop();
    if (next === undefined) { setHistVersion((v) => v + 1); return; }
    pastRef.current.push(widgetsRef.current);
    if (pastRef.current.length > MAX_HISTORY) pastRef.current.shift();
    applyingHistRef.current = true;
    preBurstRef.current = next;
    setSelectedId(null);
    setWidgets(next);
    setHistVersion((v) => v + 1);
  }, []);

  // Klavye kısayolları: Ctrl/Cmd+Z geri al, Ctrl/Cmd+Shift+Z (veya Ctrl+Y) yinele.
  useEffect(() => {
    if (!designMode || !canEditLayouts) return;
    const onKey = (e: KeyboardEvent) => {
      const el = e.target as HTMLElement | null;
      const t = el?.tagName;
      if (t === "INPUT" || t === "TEXTAREA" || t === "SELECT" || el?.isContentEditable) return;
      if (!(e.ctrlKey || e.metaKey)) return;
      const k = e.key.toLowerCase();
      if (k === "z") { e.preventDefault(); if (e.shiftKey) redo(); else undo(); }
      else if (k === "y") { e.preventDefault(); redo(); }
      else if(k==="c"){e.preventDefault();clipboardRef.current=structuredClone(widgetsRef.current.filter(w=>selectedIds.includes(w.id)));}
      else if(k==="v"&&clipboardRef.current.length){e.preventDefault();const base=widgetsRef.current;const pasted=duplicate([...base,...clipboardRef.current.map((w,i)=>({...w,id:`clipboard_${i}`}))],clipboardRef.current.map((_,i)=>`clipboard_${i}`)).slice(base.length+clipboardRef.current.length);setWidgets([...base,...pasted]);setSelectedIds(pasted.map(w=>w.id));}
      else if(k==="d"){e.preventDefault();setWidgets(duplicate(widgetsRef.current,selectedIds));}
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [designMode, canEditLayouts, undo, redo,selectedIds]);

  const { canUndo, canRedo } = useMemo(
    () => ({ canUndo: pastRef.current.length > 0, canRedo: futureRef.current.length > 0 }),
    // histVersion her geçmiş değişiminde artar → düğme durumları tazelenir.
    [histVersion],
  );

  // -------------------------------------------------------------- eylemler

  const activeLayout = layouts.find((l) => l.id === activeId) ?? null;
  const selectedWidget = useMemo(
    () => widgets.find((w) => w.id === selectedId) ?? null,
    [widgets, selectedId],
  );

  const maxZ = widgets.reduce((m, w) => Math.max(m, w.z ?? 0), 0);

  /**
   * Palete tıklayarak eklenen bileşenler basamaklandırılır; aksi halde hepsi
   * aynı noktaya yığılıp birbirini gizler. Sürükle-bırakta konum imleçten gelir.
   */
  const addWidget = (type: WidgetType, x?: number, y?: number) => {
    let px = x;
    let py = y;

    if (px == null || py == null) {
      const step = 28;
      const perRow = 6;
      const i = widgets.length;
      px = 60 + (i % perRow) * step;
      py = 60 + Math.floor(i / perRow) * step;

      // Boş bir yer bul: aynı konumda bileşen varsa kaydır.
      let guard = 0;
      while (widgets.some((w) => w.x === px && w.y === py) && guard++ < 50) {
        px += step;
        py += step;
      }
    }

    const w = createWidget(type, px, py, maxZ + 1);
    setWidgets((prev) => [...prev, w]);
    setSelectedId(w.id);
  };

  const updateWidget = (updated: WidgetModel) =>
    setWidgets((prev) => prev.map((w) => (w.id === updated.id ? updated : w)));

  const deleteSelected = () => {
    if (!selectedId) return;
    setWidgets((prev) => prev.filter((w) => w.id !== selectedId));
    setSelectedId(null);
  };

  const duplicateSelected = () => {
    if (!selectedWidget) return;
    const copy: WidgetModel = {
      ...structuredClone(selectedWidget),
      id: `w_${Math.random().toString(36).slice(2, 10)}`,
      x: selectedWidget.x + 20,
      y: selectedWidget.y + 20,
      z: maxZ + 1,
    };
    setWidgets((prev) => [...prev, copy]);
    setSelectedId(copy.id);
  };

  const layerSelected = (direction: "front" | "back") => {
    if (!selectedWidget) return;
    const minZ = widgets.reduce((m, w) => Math.min(m, w.z ?? 0), 0);
    updateWidget({
      ...selectedWidget,
      z: direction === "front" ? maxZ + 1 : minZ - 1,
    });
  };

  const handleSave = async () => {
    if (!activeLayout) return;
    setSaving(true);
    setError(null);
    try {
      await saveScadaDraft(activeLayout.id,{name:activeLayout.name,type:activeLayout.type,canvasWidth:canvas.width??1920,canvasHeight:canvas.height??1080},serializeLayout({ widgets, canvas }));
      loadingLayoutRef.current = true;
      setDirty(false);
      setSavedAt(new Date().toLocaleTimeString());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Kaydedilemedi");
    } finally {
      setSaving(false);
    }
  };
  const apply=(next:WidgetModel[])=>setWidgets(next);
  const validateDraft=async()=>{if(!activeId)return;const r=await validateScada(activeId);setValidation(r.isValid?`Validated revision ${r.candidateRevision}`:`${r.issues.length} validation error(s)`);};
  const publishDraft=async()=>{if(!activeId)return;if(!window.confirm("Publish validated revision to live runtime?"))return;await publishScada(activeId);setValidation("Published atomically");};

  const handleNew = async () => {
    const name = window.prompt(
      layoutType === LAYOUT_TYPES.ScadaProcess
        ? "Yeni süreç ekranı adı:"
        : "Yeni pano adı:",
      layoutType === LAYOUT_TYPES.ScadaProcess ? "New Process Screen" : "New Dashboard",
    );
    if (!name?.trim()) return;

    try {
      const created = await saveLayout({
        name: name.trim(),
        type: layoutType,
        isDefault: layouts.length === 0,
        layoutJson: serializeLayout({ widgets: [], canvas: {} }),
      });
      await loadLayouts(layoutType, created.id);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Ekran oluşturulamadı");
    }
  };

  const handleDuplicateLayout = async () => {
    if (!activeLayout) return;
    try {
      const created = await saveLayout({
        name: `${activeLayout.name} (copy)`,
        type: activeLayout.type,
        isDefault: false,
        layoutJson: serializeLayout({ widgets, canvas }),
      });
      await loadLayouts(layoutType, created.id);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Kopyalanamadı");
    }
  };

  const handleDeleteLayout = async () => {
    if (!activeLayout) return;
    if (!window.confirm(`"${activeLayout.name}" ekranı silinsin mi?`)) return;
    try {
      await deleteLayout(activeLayout.id);
      await loadLayouts(layoutType);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Silinemedi");
    }
  };

  const handleSetDefault = async () => {
    if (!activeLayout) return;
    try {
      await setDefaultLayout(activeLayout.id);
      await loadLayouts(layoutType, activeLayout.id);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Varsayılan yapılamadı");
    }
  };

  // ---------------------------------------------------------------- render

  return (
    <div className="flex flex-col h-[calc(100vh-8rem)] min-h-[520px]">
      {/* ---------- üst çubuk ---------- */}
      <div className="flex items-center gap-2 flex-wrap px-1 pb-2 border-b border-slate-800">
        {/* ekran tipi — yalnızca birleşik tasarımcıda gösterilir */}
        {!fixedType && (
        <div className="flex rounded-md overflow-hidden border border-slate-700">
          {(
            [
              [LAYOUT_TYPES.ScadaProcess, "SCADA Process"],
              [LAYOUT_TYPES.ExecutiveDashboard, "Executive"],
            ] as const
          ).map(([type, label]) => (
            <button
              key={type}
              onClick={() => setLayoutType(type)}
              className={`px-3 py-1.5 text-xs font-medium transition-colors ${
                layoutType === type
                  ? "bg-cyan-600 text-white"
                  : "bg-slate-900 text-slate-400 hover:text-slate-200"
              }`}
            >
              {label}
            </button>
          ))}
        </div>
        )}

        {/* düzen seçici */}
        <select
          value={activeId ?? ""}
          onChange={(e) => {
            const l = layouts.find((x) => x.id === e.target.value);
            if (l) openLayout(l);
          }}
          className="px-2 py-1.5 rounded bg-slate-900 border border-slate-700 text-xs text-slate-200 min-w-[160px]"
        >
          {layouts.length === 0 && <option value="">— ekran yok —</option>}
          {layouts.map((l) => (
            <option key={l.id} value={l.id}>
              {l.isDefault ? "★ " : ""}
              {l.name}
            </option>
          ))}
        </select>

        {canEditLayouts && (
          <>
            <ToolBtn onClick={handleNew} title="Yeni ekran"><Plus size={13} /></ToolBtn>
            <ToolBtn onClick={handleDuplicateLayout} title="Ekranı çoğalt" disabled={!activeLayout}><Copy size={13} /></ToolBtn>
            <ToolBtn onClick={handleSetDefault} title="Varsayılan yap" disabled={!activeLayout || activeLayout.isDefault}><Star size={13} /></ToolBtn>
            <ToolBtn onClick={handleDeleteLayout} title="Ekranı sil" disabled={!activeLayout} danger><Trash2 size={13} /></ToolBtn>
            <span className="w-px h-5 bg-slate-700 mx-0.5" />
            <ToolBtn onClick={undo} title="Geri al (Ctrl+Z)" disabled={!canUndo}><Undo2 size={13} /></ToolBtn>
            <ToolBtn onClick={redo} title="Yinele (Ctrl+Shift+Z)" disabled={!canRedo}><Redo2 size={13} /></ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"left"))} title="Align left" disabled={selectedIds.length<2}>AL</ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"top"))} title="Align top" disabled={selectedIds.length<2}>AT</ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"center"))} title="Align center" disabled={selectedIds.length<2}>AC</ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"right"))} title="Align right" disabled={selectedIds.length<2}>AR</ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"middle"))} title="Align middle" disabled={selectedIds.length<2}>AM</ToolBtn>
            <ToolBtn onClick={()=>apply(align(widgets,selectedIds,"bottom"))} title="Align bottom" disabled={selectedIds.length<2}>AB</ToolBtn>
            <ToolBtn onClick={()=>apply(distribute(widgets,selectedIds,"horizontal"))} title="Distribute horizontally" disabled={selectedIds.length<3}>DH</ToolBtn>
            <ToolBtn onClick={()=>apply(distribute(widgets,selectedIds,"vertical"))} title="Distribute vertically" disabled={selectedIds.length<3}>DV</ToolBtn>
            <ToolBtn onClick={()=>apply(group(widgets,selectedIds))} title="Group" disabled={selectedIds.length<2}>G</ToolBtn>
            <ToolBtn onClick={()=>apply(ungroup(widgets,selectedIds))} title="Ungroup" disabled={!selectedIds.length}>UG</ToolBtn>
            <ToolBtn onClick={()=>apply(reorder(widgets,selectedIds,"front"))} title="Bring to front" disabled={!selectedIds.length}>↑</ToolBtn>
            <ToolBtn onClick={()=>apply(reorder(widgets,selectedIds,"forward"))} title="Bring forward" disabled={!selectedIds.length}>+</ToolBtn>
            <ToolBtn onClick={()=>apply(reorder(widgets,selectedIds,"backward"))} title="Send backward" disabled={!selectedIds.length}>−</ToolBtn>
            <ToolBtn onClick={()=>apply(reorder(widgets,selectedIds,"back"))} title="Send to back" disabled={!selectedIds.length}>↓</ToolBtn>
            <ToolBtn onClick={()=>apply(duplicate(widgets,selectedIds))} title="Duplicate selection" disabled={!selectedIds.length}>D</ToolBtn>
          </>
        )}

        <div className="flex-1" />

        {dirty && <span className="text-[10px] text-amber-400">kaydedilmemiş değişiklik</span>}
        {!dirty && savedAt && (
          <span className="text-[10px] text-emerald-400 flex items-center gap-1">
            <Check size={11} /> {savedAt}
          </span>
        )}

        {/* AI üretimi — birincil eylem (yalnızca düzen düzenleyebilenler) */}
        {canEditLayouts && (
          <button
            onClick={() => setAiOpen(true)}
            title="Etiket topolojisinden otomatik ekran üret"
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs font-semibold bg-gradient-to-r from-cyan-600 to-violet-600 text-white hover:from-cyan-500 hover:to-violet-500 shadow"
          >
            <Sparkles size={13} />
            {layoutType === LAYOUT_TYPES.ScadaProcess
              ? "Create SCADA with AI"
              : "Create Dashboard with AI"}
          </button>
        )}

        {/* mod anahtarı */}
        <div className="flex rounded-md overflow-hidden border border-slate-700">
          <button
            onClick={() => setDesignMode(true)}
            className={`px-3 py-1.5 text-xs flex items-center gap-1.5 ${
              designMode ? "bg-cyan-600 text-white" : "bg-slate-900 text-slate-400 hover:text-slate-200"
            }`}
          >
            <Pencil size={12} /> Design
          </button>
          <button
            onClick={() => { setDesignMode(false); setSelectedId(null); }}
            className={`px-3 py-1.5 text-xs flex items-center gap-1.5 ${
              !designMode ? "bg-emerald-600 text-white" : "bg-slate-900 text-slate-400 hover:text-slate-200"
            }`}
          >
            <Play size={12} /> Runtime
          </button>
        </div>

        {canEditLayouts ? (
          <>
          <button
            onClick={handleSave}
            disabled={!activeLayout || saving || !dirty}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-cyan-600 text-white hover:bg-cyan-500 disabled:opacity-40"
          >
            {saving ? <Loader2 size={12} className="animate-spin" /> : <Save size={12} />}
            Save Draft
          </button>
          <button onClick={validateDraft} disabled={!activeId} className="px-3 py-1.5 rounded text-xs bg-violet-700 disabled:opacity-40">Validate</button>
          <button onClick={publishDraft} disabled={!activeId||!validation.startsWith("Validated")} className="px-3 py-1.5 rounded text-xs bg-emerald-700 disabled:opacity-40">Publish</button>
          </>
        ) : (
          <span className="text-[10px] text-gray-500 px-2">Read-only (Admin required to edit)</span>
        )}
      </div>

      {error && (
        <div className="mx-1 mt-2 px-3 py-1.5 rounded bg-red-900/40 border border-red-800 text-red-300 text-xs flex items-center gap-2">
          <AlertTriangle size={13} /> {error}
        </div>
      )}

      {aiOpen && (
        <AiGenerateModal
          layoutType={layoutType}
          onClose={() => setAiOpen(false)}
          onGenerated={async (result) => {
            // Üretilen ilk sayfayı aç; tasarımcı listesi yenilenir.
            const firstId = result.savedLayoutIds[0];
            await loadLayouts(layoutType, firstId);
            setDesignMode(true);
          }}
        />
      )}

      {/* ---------- gövde ---------- */}
      <div className="flex-1 min-h-0 flex mt-2 border border-slate-800 rounded-lg overflow-hidden">
        {designMode && <Palette layoutType={layoutType} onAdd={(t) => addWidget(t)} />}
        {designMode&&<TemplatesPanel onPlace={t=>{const w=createWidget(t.kind==="Symbol"?"symbolInstance":"faceplateInstance",80,80,maxZ+1);w.templateId=t.id;w.templateRevision=t.publishedRevision??t.draftRevision;setWidgets(x=>[...x,w]);setSelectedIds([w.id])}}/>}

        <div className="flex-1 min-w-0 relative">
          {loading ? (
            <div className="absolute inset-0 flex items-center justify-center text-slate-500 gap-2 text-sm">
              <Loader2 size={16} className="animate-spin" /> Yükleniyor…
            </div>
          ) : !activeLayout ? (
            <div className="absolute inset-0 flex flex-col items-center justify-center gap-3 text-center px-6">
              <p className="text-slate-400 text-sm">
                Bu kategoride henüz ekran yok.
              </p>
              <button
                onClick={handleNew}
                className="flex items-center gap-1.5 px-4 py-2 rounded text-xs bg-cyan-600 text-white hover:bg-cyan-500"
              >
                <Plus size={13} /> İlk ekranı oluştur
              </button>
            </div>
          ) : (
            // Tasarımcıda kontrol widget'ları ASLA yazma yapmaz (interactive=false).
            <ControlProvider value={{ tags, interactive: false, onRequestWrite: () => undefined }}>
              <DesignerCanvas
                widgets={widgets}
                canvas={canvas}
                designMode={designMode}
                selectedId={selectedId}
                onSelect={setSelectedId}
                selectedIds={selectedIds}
                onSelectionChange={setSelectedIds}
                onChange={setWidgets}
                onDropWidget={(type, x, y) => addWidget(type as WidgetType, x, y)}
              />
            </ControlProvider>
          )}
        </div>

        {designMode && (
          <Inspector
            widget={selectedWidget}
            tags={tags}
            onChange={updateWidget}
            onDelete={deleteSelected}
            onDuplicate={duplicateSelected}
            onLayer={layerSelected}
            canvas={canvas}
            onCanvasChange={setCanvas}
          />
        )}
        {designMode&&<LayersPanel widgets={widgets} selected={selectedIds} onSelect={ids=>{setSelectedIds(ids);setSelectedId(ids.at(-1)??null)}} onChange={setWidgets}/>}
      </div>
      <div className="text-[10px] px-2 py-1 border-t border-slate-800 text-slate-400">{validation} · PREVIEW / NOT LIVE · {canvas.width??1920}×{canvas.height??1080} · Grid {canvas.showGrid===false?"off":"on"}</div>
    </div>
  );
}

function ToolBtn({
  children, onClick, title, disabled, danger,
}: {
  children: React.ReactNode;
  onClick: () => void;
  title: string;
  disabled?: boolean;
  danger?: boolean;
}) {
  return (
    <button
      title={title}
      onClick={onClick}
      disabled={disabled}
      className={`p-1.5 rounded border border-slate-700 bg-slate-900 disabled:opacity-30 ${
        danger ? "text-red-400 hover:bg-red-950" : "text-slate-300 hover:bg-slate-800"
      }`}
    >
      {children}
    </button>
  );
}
