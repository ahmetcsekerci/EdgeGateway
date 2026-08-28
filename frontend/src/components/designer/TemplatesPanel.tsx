import { useCallback, useEffect, useState } from "react";
import { X } from "lucide-react";
import { getScadaTemplates, publishScadaTemplate, saveScadaTemplate, type ScadaTemplate } from "@/api/scada";

export default function TemplatesPanel({ onPlace }: { onPlace: (template: ScadaTemplate) => void }) {
  const [kind, setKind] = useState<"Symbol" | "Faceplate">("Symbol");
  const [items, setItems] = useState<ScadaTemplate[]>([]);
  const [creating, setCreating] = useState(false);
  const [name, setName] = useState("");
  const [roles, setRoles] = useState("");
  const [error, setError] = useState("");
  const load = useCallback(() => getScadaTemplates(kind).then(setItems).catch((cause) => setError(cause instanceof Error ? cause.message : String(cause))), [kind]);
  useEffect(() => { void load(); }, [load]);
  const openCreate = () => { setName(""); setRoles(kind === "Symbol" ? "RunStatus, Fault, Speed" : "RunStatus, Speed, Current, Temperature, StartCommand, StopCommand"); setError(""); setCreating(true); };
  const create = async () => { try { await saveScadaTemplate({ name: name.trim(), kind, documentJson: JSON.stringify({ roles: roles.split(",").map((role) => role.trim()).filter(Boolean), quality: { unknown: "Unknown", bad: "Bad" } }) }); setCreating(false); await load(); } catch (cause) { setError(cause instanceof Error ? cause.message : String(cause)); } };
  return <div className="h-full overflow-auto bg-slate-950 p-2" data-testid="template-library">
    <div className="mb-2 flex gap-1">{(["Symbol", "Faceplate"] as const).map((value) => <button key={value} onClick={() => setKind(value)} className={`rounded px-2 py-1 text-[10px] ${kind === value ? "bg-cyan-700" : "bg-slate-800"}`}>{value}s</button>)}</div>
    <button onClick={openCreate} className="mb-2 w-full rounded border border-dashed border-slate-700 p-1 text-xs">+ Template</button>
    {error && <div role="alert" className="mb-2 rounded border border-red-900 bg-red-950/40 p-2 text-[10px] text-red-300">{error}</div>}
    {items.map((template) => <div key={template.id} className="mb-1 rounded border border-slate-800 p-2 text-xs"><b>{template.name}</b><div className="text-[9px] text-slate-500">draft {template.draftRevision} · published {template.publishedRevision ?? "—"}</div><div className="mt-1 flex gap-1"><button onClick={() => onPlace(template)} className="bg-slate-800 px-1">Place</button><button onClick={async () => { await publishScadaTemplate(template.id); await load(); }} className="bg-emerald-900 px-1">Publish</button></div></div>)}
    {creating && <div className="fixed inset-0 z-[70] flex items-center justify-center bg-black/65 p-4"><section role="dialog" aria-modal="true" aria-label={`New ${kind} template`} className="w-full max-w-md rounded-lg border border-slate-700 bg-slate-950"><header className="flex items-center justify-between border-b border-slate-800 px-4 py-3"><h2 className="text-sm font-semibold">New {kind} template</h2><button aria-label="Close template editor" onClick={() => setCreating(false)}><X size={16}/></button></header><div className="space-y-3 p-4"><label className="block text-xs text-slate-400">Name<input autoFocus className="mt-1 w-full rounded border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-white" value={name} onChange={(event) => setName(event.target.value)} /></label><label className="block text-xs text-slate-400">Semantic roles<textarea className="mt-1 h-24 w-full rounded border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-white" value={roles} onChange={(event) => setRoles(event.target.value)} /></label></div><footer className="flex justify-end gap-2 border-t border-slate-800 px-4 py-3"><button className="rounded bg-slate-800 px-3 py-1.5 text-xs" onClick={() => setCreating(false)}>Cancel</button><button disabled={!name.trim()} className="rounded bg-cyan-700 px-3 py-1.5 text-xs disabled:opacity-40" onClick={() => void create()}>Create</button></footer></section></div>}
  </div>;
}
