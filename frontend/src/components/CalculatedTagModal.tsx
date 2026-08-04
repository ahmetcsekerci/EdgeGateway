// =====================================================
// EdgeGateway — Hesaplanan etiket tanımlama penceresi
//
// Formül canlı etiket değerleriyle test edilebilir; kaydetmeden önce
// sözdizimi doğrulanır (sunucu da ayrıca doğrular).
// =====================================================

import { useCallback, useEffect, useState } from "react";
import {
  Calculator, Check, Loader2, Play, X, AlertTriangle, Plus,
} from "lucide-react";
import { testExpression, validateExpression, type ExpressionTestResult } from "@/api/scada";
import { createTag, updateTag } from "@/api/client";
import type { TagDefinition } from "@/api/types";

const FUNCTIONS = [
  "abs", "sqrt", "round", "floor", "ceil", "pow", "log",
  "min", "max", "avg", "sum", "clamp", "if",
];

interface Props {
  /** Düzenlenecek etiket; yoksa yeni oluşturulur. */
  editing?: TagDefinition | null;
  tags: TagDefinition[];
  onClose: () => void;
  onSaved: () => void;
}

export default function CalculatedTagModal({ editing, tags, onClose, onSaved }: Props) {
  const [tagId, setTagId] = useState(editing?.tagId ?? "");
  const [name, setName] = useState(editing?.name ?? "");
  const [unit, setUnit] = useState(editing?.unit ?? "");
  const [decimals] = useState(2);
  const [expression, setExpression] = useState(editing?.expression ?? "");
  const [enabled, setEnabled] = useState(editing?.enabled ?? true);

  const [result, setResult] = useState<ExpressionTestResult | null>(null);
  const [testing, setTesting] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Yazarken sözdizimini kısa gecikmeyle doğrula (canlı geri bildirim).
  useEffect(() => {
    if (!expression.trim()) {
      setResult(null);
      return;
    }
    const t = setTimeout(async () => {
      try {
        setResult(await validateExpression(expression));
      } catch {
        /* doğrulama kritik değil */
      }
    }, 400);
    return () => clearTimeout(t);
  }, [expression]);

  const runTest = useCallback(async () => {
    setTesting(true);
    setError(null);
    try {
      setResult(await testExpression(expression));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Test başarısız");
    } finally {
      setTesting(false);
    }
  }, [expression]);

  const insertTag = (id: string) => {
    setExpression((prev) => `${prev}[${id}]`);
  };

  const save = async () => {
    if (!tagId.trim()) {
      setError("Etiket kimliği (TagId) zorunludur.");
      return;
    }
    if (!expression.trim()) {
      setError("İfade zorunludur.");
      return;
    }

    setSaving(true);
    setError(null);
    try {
      const payload: TagDefinition = {
        ...(editing ?? {
          description: "",
          address: "",
          dataType: "double",
          protocol: "calculated",
          adapterInstance: "",
          scanRateMs: 0,
          deadband: 0,
          writable: false,
        }),
        tagId: tagId.trim(),
        name: name.trim() || tagId.trim(),
        unit: unit.trim(),
        enabled,
        isCalculated: true,
        expression: expression.trim(),
        // Hesaplanan etiket asla yazılabilir olamaz.
        writable: false,
        dataType: "double",
        protocol: "calculated",
      } as TagDefinition;

      if (editing?.id != null) {
        await updateTag(editing.id, payload);
      } else {
        await createTag(payload);
      }
      onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Kaydedilemedi");
    } finally {
      setSaving(false);
    }
  };

  const input =
    "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600";

  const syntaxOk = result?.valid ?? null;

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-2xl max-h-[92vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800 sticky top-0 bg-gray-900 z-10">
          <h3 className="text-sm font-semibold text-white flex items-center gap-2">
            <Calculator size={16} className="text-industrial-500" />
            {editing ? "Edit Calculated Tag" : "Create Calculated Tag"}
          </h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white"><X size={16} /></button>
        </div>

        <div className="p-4 space-y-3">
          {error && (
            <div className="px-3 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-xs flex items-center gap-2">
              <AlertTriangle size={13} /> {error}
            </div>
          )}

          <div className="grid grid-cols-2 gap-3">
            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Tag ID *</span>
              <input
                className={`${input} font-mono mt-1`}
                value={tagId}
                disabled={!!editing}
                placeholder="Calc_Power"
                onChange={(e) => setTagId(e.target.value)}
              />
            </label>
            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Display name</span>
              <input className={`${input} mt-1`} value={name}
                onChange={(e) => setName(e.target.value)} placeholder="Calculated Power" />
            </label>
            <label className="block text-sm">
              <span className="text-gray-400 text-xs">Unit</span>
              <input className={`${input} mt-1`} value={unit}
                onChange={(e) => setUnit(e.target.value)} placeholder="kW" />
            </label>
            <label className="flex items-end gap-2 text-sm pb-1.5">
              <input type="checkbox" checked={enabled}
                onChange={(e) => setEnabled(e.target.checked)}
                className="rounded bg-gray-800 border-gray-600 accent-industrial-500" />
              <span className="text-gray-300">Enabled</span>
            </label>
          </div>

          {/* ---- ifade ---- */}
          <label className="block text-sm">
            <span className="text-gray-400 text-xs">
              Expression * — reference tags with <code className="text-industrial-400">[TagId]</code>
            </span>
            <textarea
              className={`${input} font-mono mt-1 h-20 resize-y`}
              value={expression}
              onChange={(e) => setExpression(e.target.value)}
              placeholder="([ns=3;s=FastUInt1] * 2.5) / 10"
              spellCheck={false}
            />
          </label>

          {/* sözdizimi durumu */}
          {expression.trim() && syntaxOk !== null && (
            <div
              className={`px-3 py-1.5 rounded text-xs flex items-center gap-2 ${
                syntaxOk
                  ? "bg-emerald-900/30 border border-emerald-800 text-emerald-300"
                  : "bg-red-900/40 border border-red-800 text-red-300"
              }`}
            >
              {syntaxOk ? <Check size={12} /> : <AlertTriangle size={12} />}
              {syntaxOk
                ? `Syntax OK — references: ${result?.referencedTags.join(", ") || "none"}`
                : result?.error}
            </div>
          )}

          {/* test sonucu */}
          {result?.evaluated && (
            <div className="px-3 py-2 rounded bg-gray-950 border border-gray-700 text-xs space-y-1">
              <div className="flex items-center justify-between">
                <span className="text-gray-400">Live result</span>
                <span className="text-lg font-bold text-industrial-400 tabular-nums">
                  {result.value.toFixed(decimals)}
                  {unit && <span className="text-[10px] ml-1 text-gray-500">{unit}</span>}
                </span>
              </div>
              {result.inputs.length > 0 && (
                <div className="text-gray-500 font-mono text-[10px] space-y-0.5">
                  {result.inputs.map((i) => (
                    <div key={i.tagId}>{i.tagId} = {i.value}</div>
                  ))}
                </div>
              )}
            </div>
          )}

          {result && !result.evaluated && result.valid && result.missingTags.length > 0 && (
            <div className="px-3 py-1.5 rounded bg-amber-900/30 border border-amber-800 text-amber-300 text-xs">
              No live value yet for: {result.missingTags.join(", ")}
            </div>
          )}

          {/* etiket ekleyici */}
          <div>
            <span className="text-gray-400 text-xs">Insert tag reference</span>
            <div className="mt-1 flex flex-wrap gap-1 max-h-24 overflow-y-auto">
              {tags
                .filter((t) => !t.isCalculated || t.tagId !== tagId)
                .slice(0, 40)
                .map((t) => (
                  <button
                    key={t.tagId}
                    onClick={() => insertTag(t.tagId)}
                    title={t.tagId}
                    className="flex items-center gap-1 px-1.5 py-0.5 rounded bg-gray-800 border border-gray-700 text-[10px] text-gray-300 hover:border-industrial-600 font-mono"
                  >
                    <Plus size={9} />
                    {t.name || t.tagId}
                  </button>
                ))}
            </div>
          </div>

          <div className="text-[10px] text-gray-600">
            Functions: {FUNCTIONS.join(", ")} · operators: + − * / % ^ · comparisons: &gt; &lt; &gt;= &lt;= == != &amp;&amp; ||
          </div>
        </div>

        <div className="px-4 py-3 border-t border-gray-800 flex justify-between gap-2 sticky bottom-0 bg-gray-900">
          <button
            onClick={runTest}
            disabled={testing || !expression.trim()}
            className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-200 hover:bg-gray-700 disabled:opacity-40"
          >
            {testing ? <Loader2 size={12} className="animate-spin" /> : <Play size={12} />}
            Test with live values
          </button>
          <div className="flex gap-2">
            <button onClick={onClose}
              className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700">
              Cancel
            </button>
            <button
              onClick={save}
              disabled={saving || syntaxOk === false}
              className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
            >
              {saving && <Loader2 size={12} className="animate-spin" />}
              Save
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
