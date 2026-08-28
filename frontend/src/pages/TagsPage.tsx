import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import {
  getTags,
  createTag,
  updateTag,
  deleteTag,
  bulkDeleteTags,
  request,
  download,
} from "@/api/client";
import type { TagDefinition } from "@/api/types";
import { listAdapters, type AdapterInstanceRecord } from "@/api/adapters";
import {
  Plus,
  Search,
  Trash2,
  Edit,
  Eye,
  Upload,
  Download,
  FolderTree,
  ChevronLeft,
  ChevronRight,
  Loader2,
  X,
  Zap,
} from "lucide-react";
import { writeTag } from "@/api/scada";
// CSV/XLSX import and export are handled by the backend engineering pipeline;
// no spreadsheet parser is shipped in the browser bundle.
import DiscoveryModal from "@/components/DiscoveryModal";
import CalculatedTagModal from "@/components/CalculatedTagModal";
import TagHierarchyTree, { matchesPrefix } from "@/components/TagHierarchyTree";
import { Calculator } from "lucide-react";

// --------- helpers ---------
const PAGE_SIZE = 15;

// C# EdgeGateway.Core.Models.TagDefinition ile birebir eslesir.
const emptyTag: TagDefinition = {
  tagId: "",
  name: "",
  description: "",
  unit: "",
  enabled: true,
  address: "",
  dataType: "float",
  protocol: "opcua",
  adapterInstance: "",
  scanRateMs: 0,
  deadband: 0,
  isCalculated: false,
  expression: "",
  writable: false,
};

/** Adaptör örneğinin protokolünü tag'in kanonik protocol alanına çevirir. */
function protocolFromAdapter(protocol: string): string {
  const s = (protocol || "").toLowerCase();
  if (s.includes("opc")) return "opcua";
  if (s.includes("modbus")) return "modbus";
  return "mqtt";
}

const DATA_TYPE_OPTIONS = [
  "float",
  "double",
  "int16",
  "uint16",
  "int32",
  "uint32",
  "int64",
  "uint64",
  "bool",
  "string",
];

// --------- Component ---------
export default function TagsPage() {
  const navigate = useNavigate();
  const [tags, setTags] = useState<TagDefinition[]>([]);
  const [adapters, setAdapters] = useState<AdapterInstanceRecord[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  // Hiyerarşi ağacı (Area→Equipment) görünürlüğü ve seçili yol öneki.
  const TREE_KEY = "edgegateway_tags_tree";
  const [showTree, setShowTree] = useState(
    () => localStorage.getItem(TREE_KEY) === "1",
  );
  const [treePrefix, setTreePrefix] = useState<string[]>([]);
  const toggleTree = () => {
    setShowTree((v) => {
      const nv = !v;
      localStorage.setItem(TREE_KEY, nv ? "1" : "0");
      if (!nv) setTreePrefix([]);
      return nv;
    });
  };
  const [filterProtocol, setFilterProtocol] = useState("all");
  const [filterActive, setFilterActive] = useState<
    "all" | "active" | "inactive"
  >("all");
  const [page, setPage] = useState(0);
  const fileRef = useRef<HTMLInputElement>(null);
  const [engineeringPlan, setEngineeringPlan] = useState<any>(null);

  // Toplu seçim (satır id'lerine göre) + toplu silme onayı.
  const [selected, setSelected] = useState<Set<number>>(new Set());
  const [bulkDeleteOpen, setBulkDeleteOpen] = useState(false);
  const [bulkDeleting, setBulkDeleting] = useState(false);
  const [bulkBusy, setBulkBusy] = useState(false);
  const headerCbRef = useRef<HTMLInputElement>(null);

  // Modal state
  const [modalOpen, setModalOpen] = useState(false);
  const [editingTag, setEditingTag] = useState<TagDefinition>(emptyTag);
  const [saving, setSaving] = useState(false);

  // Delete confirm
  const [deleteTarget, setDeleteTarget] = useState<TagDefinition | null>(null);

  // Değer zorlama (force/simulate) — yazılabilir etikete manuel kontrol değeri
  const [forceTarget, setForceTarget] = useState<TagDefinition | null>(null);
  const [forceValue, setForceValue] = useState("");
  const [forcing, setForcing] = useState(false);
  const [forceMsg, setForceMsg] = useState<{ ok: boolean; text: string } | null>(
    null,
  );

  const openForce = (t: TagDefinition) => {
    setForceTarget(t);
    setForceValue("");
    setForceMsg(null);
  };

  const submitForce = async () => {
    if (!forceTarget || forceTarget.id == null) return;
    const num = Number(forceValue);
    if (forceValue.trim() === "" || Number.isNaN(num)) {
      setForceMsg({ ok: false, text: "Geçerli bir sayısal değer girin." });
      return;
    }
    setForcing(true);
    setForceMsg(null);
    try {
      // writeTag sunucu tarafı SBO akışını yürütür: /select (arm) → /write (operate).
      await writeTag(forceTarget.id, num);
      setForceMsg({ ok: true, text: `Değer yazıldı: ${num}` });
    } catch (e) {
      setForceMsg({
        ok: false,
        text: e instanceof Error ? e.message : "Yazma başarısız.",
      });
    } finally {
      setForcing(false);
    }
  };

  // Discovery modal
  const [discoveryOpen, setDiscoveryOpen] = useState(false);

  // Hesaplanan etiket sekmesi + penceresi
  const [tab, setTab] = useState<"physical" | "calculated">("physical");
  const [calcModalOpen, setCalcModalOpen] = useState(false);
  const [editingCalc, setEditingCalc] = useState<TagDefinition | null>(null);

  // --------- fetch ---------
  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await getTags();
      setTags(data);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Failed to load tags");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  useEffect(() => {
    listAdapters()
      .then((list) => setAdapters(list.map((s) => s.instance)))
      .catch(() => setAdapters([]));
  }, []);

  // --------- filtered / paginated ---------
  const filtered = useMemo(() => {
    // Sekme, fiziksel ve hesaplanan etiketleri ayırır.
    let list = tags.filter((t) =>
      tab === "calculated" ? t.isCalculated : !t.isCalculated,
    );
    if (search) {
      const q = search.toLowerCase();
      list = list.filter(
        (t) =>
          t.tagId.toLowerCase().includes(q) ||
          t.name.toLowerCase().includes(q) ||
          t.address.toLowerCase().includes(q) ||
          t.description.toLowerCase().includes(q),
      );
    }
    if (filterActive === "active") list = list.filter((t) => t.enabled);
    if (filterActive === "inactive") list = list.filter((t) => !t.enabled);
    if (filterProtocol !== "all") {
      list = list.filter(
        (t) => (t.protocol || "").toLowerCase() === filterProtocol,
      );
    }
    if (treePrefix.length > 0) {
      list = list.filter((t) => matchesPrefix(t.tagId, treePrefix));
    }
    return list;
  }, [tags, search, filterActive, filterProtocol, tab, treePrefix]);

  const totalPages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE));
  const paged = filtered.slice(page * PAGE_SIZE, (page + 1) * PAGE_SIZE);

  // --------- bulk selection ---------
  const pageIds = useMemo(
    () =>
      paged
        .map((t) => t.id)
        .filter((id): id is number => id != null),
    [paged],
  );
  const allPageSelected =
    pageIds.length > 0 && pageIds.every((id) => selected.has(id));
  const somePageSelected = pageIds.some((id) => selected.has(id));

  // Native checkbox "indeterminate" yalnızca imperatif olarak ayarlanır.
  useEffect(() => {
    if (headerCbRef.current) {
      headerCbRef.current.indeterminate = somePageSelected && !allPageSelected;
    }
  }, [somePageSelected, allPageSelected]);

  const clearSelection = () => setSelected(new Set());

  const toggleSelect = (id: number) =>
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });

  const toggleSelectAllOnPage = () =>
    setSelected((prev) => {
      const next = new Set(prev);
      if (allPageSelected) pageIds.forEach((id) => next.delete(id));
      else pageIds.forEach((id) => next.add(id));
      return next;
    });

  // --------- CRUD ---------
  const openCreate = () => {
    const adapter = adapters[0];
    setError(null);
    setEditingTag({
      ...emptyTag,
      adapterInstance: adapter?.id ?? "",
      protocol: adapter ? protocolFromAdapter(adapter.protocol) : "",
    });
    setModalOpen(true);
  };

  const openEdit = (t: TagDefinition) => {
    setError(null);
    setEditingTag({ ...t });
    setModalOpen(true);
  };

  const handleSave = async () => {
    if (!editingTag.tagId.trim()) {
      setError("Tag ID is required.");
      return;
    }

    setSaving(true);
    setError(null);
    try {
      // Var olan kayit satir kimligiyle guncellenir, yenisi POST ile olusturulur.
      if (editingTag.id != null) {
        await updateTag(editingTag.id, editingTag);
      } else {
        await createTag(editingTag);
      }
      setModalOpen(false);
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Save failed");
    } finally {
      setSaving(false);
    }
  };

  const confirmDelete = async () => {
    if (!deleteTarget) return;
    if (deleteTarget.id == null) {
      setError("Tag has no database id; reload the list and try again.");
      setDeleteTarget(null);
      return;
    }
    try {
      await deleteTag(deleteTarget.id);
      setDeleteTarget(null);
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Delete failed");
    }
  };

  const confirmBulkDelete = async () => {
    const ids = [...selected];
    if (ids.length === 0) return;
    setBulkDeleting(true);
    setError(null);
    try {
      await bulkDeleteTags(ids);
      setBulkDeleteOpen(false);
      clearSelection();
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Bulk delete failed");
    } finally {
      setBulkDeleting(false);
    }
  };

  // Seçili etiketlere ortak alan değişikliği (etkinleştir/pasifleştir, adaptör yeniden atama).
  const runBulkUpdate = async (changes: { enabled?: boolean; adapterInstance?: string }) => {
    const ids = [...selected];
    if (ids.length === 0) return;
    setBulkBusy(true);
    setError(null);
    try {
      const plan = await request<any>("/tag-engineering/bulk/preview", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ ids, ...changes }) });
      setEngineeringPlan(plan);
      clearSelection();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Bulk update failed");
    } finally {
      setBulkBusy(false);
    }
  };

  // --------- Reviewed CSV/XLSX engineering pipeline ---------
  const handleFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    const format = file.name.toLowerCase().endsWith(".csv") ? "csv" : "xlsx";
    setSaving(true);
    try {
      const plan = await request<any>(`/tag-engineering/imports/${format}/preview`, {
        method: "POST", body: file, headers: { "Content-Type": file.type || "application/octet-stream" },
      });
      setEngineeringPlan(plan);
    } catch (err) { setError(err instanceof Error ? err.message : "Import validation failed"); }
    finally { setSaving(false); if (fileRef.current) fileRef.current.value = ""; }
  };

  const applyEngineeringPlan = async () => {
    if (!engineeringPlan?.canApply || !confirm("Apply the reviewed Tag change plan atomically?")) return;
    setSaving(true);
    try {
      await request("/tag-engineering/imports/apply", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ plan: engineeringPlan, reason: "Reviewed in Engineering UI" }) });
      setEngineeringPlan(null); await load();
    } catch (err) { setError(err instanceof Error ? err.message : "Transactional apply failed"); }
    finally { setSaving(false); }
  };

  const handleExport = (format: "csv" | "xlsx") => download(`/tag-engineering/export/${format}`, `tags.${format}`).catch((e) => setError(String(e)));

  const previewTemplate = async () => {
    const assetId = prompt("Asset stable ID"); const templateId = prompt("AssetTemplate stable ID");
    if (!assetId || !templateId) return;
    const deviceId = prompt("Device stable ID (optional)") || null; const connectionId = prompt("Southbound Connection ID") || null;
    try { setEngineeringPlan(await request<any>("/tag-engineering/templates/preview", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ assetId, templateId, deviceId, connectionId, protocol: prompt("Protocol", "OpcUa") || "OpcUa", addressBindings: {} }) })); }
    catch (err) { setError(err instanceof Error ? err.message : "Template preview failed"); }
  };

  // --------- render ---------
  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white">Tag Management</h2>
        <div className="flex gap-2 flex-wrap">
          <button
            onClick={() => handleExport("csv")}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <Download size={14} /> CSV schema
          </button>
          <label className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700 cursor-pointer">
            <Upload size={14} /> Import CSV/XLSX
            <input
              type="file"
              accept=".xlsx,.xls,.csv"
              ref={fileRef}
              onChange={handleFile}
              className="hidden"
            />
          </label>
          <button
            onClick={() => handleExport("xlsx")}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <Download size={14} /> Export XLSX
          </button>
          <button onClick={previewTemplate} className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 border border-gray-700">
            <FolderTree size={14} /> Instantiate Asset Template
          </button>
          <button
            onClick={() => setDiscoveryOpen(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-300 hover:bg-industrial-600/30 border border-industrial-700"
          >
            <Search size={14} /> Scan Network
          </button>
          {tab === "calculated" ? (
            <button
              onClick={() => { setEditingCalc(null); setCalcModalOpen(true); }}
              className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
            >
              <Calculator size={14} /> New Calculated Tag
            </button>
          ) : (
            <button
              onClick={openCreate}
              className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
            >
              <Plus size={14} /> New Tag
            </button>
          )}
        </div>
      </div>

      {/* Error */}
      {engineeringPlan && (
        <section className="rounded-lg border border-cyan-800 bg-slate-950 p-4 space-y-3">
          <div className="flex justify-between"><div><h3 className="font-semibold text-cyan-200">Import preview — no changes applied</h3><p className="text-xs text-gray-400">Create / Update / Unchanged / Conflict / Invalid with field-level differences.</p></div><button onClick={() => setEngineeringPlan(null)}><X size={16}/></button></div>
          <div className="max-h-64 overflow-auto text-xs space-y-1">{engineeringPlan.items?.map((item: any) => <div key={item.row} className="rounded bg-gray-900 p-2"><b>{item.kind}</b> · row {item.row} · {item.proposed?.canonicalPath || item.proposed?.tagId}<div className="text-gray-400">{item.differences?.map((d:any) => `${d.field}: ${d.previous ?? "∅"} → ${d.next ?? "∅"}`).join("; ")}{item.errors?.join("; ")}</div></div>)}</div>
          <button disabled={!engineeringPlan.canApply || saving} onClick={applyEngineeringPlan} className="rounded bg-cyan-700 px-3 py-2 text-xs disabled:opacity-40">Confirm transactional apply</button>
        </section>
      )}

      {error && (
        <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
          <span>{error}</span>
          <button onClick={() => setError(null)} className="hover:text-white">
            <X size={14} />
          </button>
        </div>
      )}

      {/* Physical / Calculated tabs */}
      <div className="flex gap-1 border-b border-gray-800">
        {([
          ["physical", `Physical (${tags.filter((t) => !t.isCalculated).length})`],
          ["calculated", `Calculated (${tags.filter((t) => t.isCalculated).length})`],
        ] as const).map(([key, label]) => (
          <button
            key={key}
            onClick={() => { setTab(key); setPage(0); clearSelection(); }}
            className={`px-4 py-2 text-xs font-medium border-b-2 -mb-px transition-colors ${
              tab === key
                ? "border-industrial-500 text-white"
                : "border-transparent text-gray-500 hover:text-gray-300"
            }`}
          >
            {label}
          </button>
        ))}
      </div>

      {/* Filters */}
      <div className="flex gap-3 flex-wrap">
        <div className="relative">
          <Search
            size={14}
            className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
          />
          <input
            type="text"
            placeholder="Search tags..."
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setPage(0);
            }}
            className="pl-8 pr-3 py-1.5 rounded bg-gray-900 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600 w-48"
          />
        </div>
        <select
          value={filterProtocol}
          onChange={(e) => {
            setFilterProtocol(e.target.value);
            setPage(0);
          }}
          className="px-3 py-1.5 rounded bg-gray-900 border border-gray-700 text-sm text-gray-300 focus:outline-none"
        >
          <option value="all">All Protocols</option>
          <option value="opcua">OPC UA</option>
          <option value="modbus">Modbus</option>
          <option value="mqtt">MQTT</option>
        </select>
        <select
          value={filterActive}
          onChange={(e) => {
            setFilterActive(e.target.value as typeof filterActive);
            setPage(0);
          }}
          className="px-3 py-1.5 rounded bg-gray-900 border border-gray-700 text-sm text-gray-300 focus:outline-none"
        >
          <option value="all">All Status</option>
          <option value="active">Active</option>
          <option value="inactive">Inactive</option>
        </select>

        <button
          onClick={toggleTree}
          title="Toggle Area/Equipment hierarchy tree"
          className={`flex items-center gap-1.5 px-3 py-1.5 rounded text-xs border ${
            showTree
              ? "bg-industrial-900/50 text-industrial-200 border-industrial-700"
              : "bg-gray-800 text-gray-300 border-gray-700 hover:bg-gray-700"
          }`}
        >
          <FolderTree size={14} /> Hierarchy
        </button>
      </div>

      {/* Table (+ optional hierarchy tree) */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="flex">
          {showTree && (
            <TagHierarchyTree
              tags={tags.filter((t) => (tab === "calculated" ? t.isCalculated : !t.isCalculated))}
              selected={treePrefix}
              onSelect={(p) => { setTreePrefix(p); setPage(0); }}
            />
          )}
          <div className="flex-1 min-w-0">
        {loading ? (
          <div className="px-4 py-10 text-center text-gray-500 flex items-center justify-center gap-2">
            <Loader2 size={16} className="animate-spin" /> Loading...
          </div>
        ) : paged.length === 0 ? (
          <div className="px-4 py-10 text-center text-gray-500">
            No tags found.
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-gray-950 text-gray-400 text-left">
                <tr>
                  <th className="px-3 py-2 font-medium w-8">
                    <input
                      ref={headerCbRef}
                      type="checkbox"
                      checked={allPageSelected}
                      onChange={toggleSelectAllOnPage}
                      title="Select all on this page"
                      className="rounded bg-gray-800 border-gray-600 cursor-pointer"
                    />
                  </th>
                  <th className="px-4 py-2 font-medium w-10">#</th>
                  <th className="px-4 py-2 font-medium">Tag ID</th>
                  <th className="px-4 py-2 font-medium">Name</th>
                  {tab === "calculated" ? (
                    <th className="px-4 py-2 font-medium">Expression</th>
                  ) : (
                    <>
                      <th className="px-4 py-2 font-medium">Address</th>
                      <th className="px-4 py-2 font-medium">Adapter / Device</th>
                    </>
                  )}
                  <th className="px-4 py-2 font-medium">Type</th>
                  <th className="px-4 py-2 font-medium">Write</th>
                  <th className="px-4 py-2 font-medium">Status</th>
                  <th className="px-4 py-2 font-medium w-24">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {paged.map((t, i) => (
                  <tr
                    key={t.tagId}
                    className={
                      t.id != null && selected.has(t.id)
                        ? "bg-industrial-600/10 hover:bg-industrial-600/20"
                        : "hover:bg-gray-800/40"
                    }
                  >
                    <td className="px-3 py-2">
                      {t.id != null && (
                        <input
                          type="checkbox"
                          checked={selected.has(t.id)}
                          onChange={() => toggleSelect(t.id as number)}
                          className="rounded bg-gray-800 border-gray-600 cursor-pointer"
                        />
                      )}
                    </td>
                    <td className="px-4 py-2 text-gray-600">
                      {page * PAGE_SIZE + i + 1}
                    </td>
                    <td className="px-4 py-2 font-mono text-xs">
                      {t.id != null ? (
                        <button
                          onClick={() => navigate(`/app/tags/${t.id}`)}
                          className="text-industrial-300 hover:text-industrial-200 hover:underline text-left"
                          title="Open tag details"
                        >
                          {t.tagId}
                        </button>
                      ) : (
                        <span className="text-white">{t.tagId}</span>
                      )}
                    </td>
                    <td className="px-4 py-2 text-gray-200">{t.name || "—"}</td>
                    {tab === "calculated" ? (
                      <td
                        className="px-4 py-2 text-industrial-300 font-mono text-xs max-w-md truncate"
                        title={t.expression}
                      >
                        {t.expression || "—"}
                      </td>
                    ) : (
                      <>
                        <td className="px-4 py-2 text-gray-400 font-mono text-xs">
                          {t.address || "—"}
                        </td>
                        <td className="px-4 py-2 text-gray-300 font-mono text-xs">
                          {t.adapterInstance || t.protocol || "—"}
                        </td>
                      </>
                    )}
                    <td className="px-4 py-2 text-gray-400 font-mono text-xs">
                      {t.dataType}
                    </td>
                    <td className="px-4 py-2 text-xs">
                      {t.isCalculated ? (
                        <span className="text-gray-600">calc</span>
                      ) : t.writable ? (
                        <span className="text-amber-400" title="Kontrol komutu kabul eder">R/W</span>
                      ) : (
                        <span className="text-gray-600">R</span>
                      )}
                    </td>
                    <td className="px-4 py-2">
                      <span
                        className={`inline-block px-2 py-0.5 rounded-full text-xs font-medium ${
                          t.enabled
                            ? "bg-green-900/50 text-green-400 border border-green-800"
                            : "bg-gray-800 text-gray-500 border border-gray-700"
                        }`}
                      >
                        {t.enabled ? "Active" : "Inactive"}
                      </span>
                    </td>
                    <td className="px-4 py-2">
                      <div className="flex gap-1">
                        <button
                          onClick={() =>
                            t.id != null && navigate(`/app/tags/${t.id}`)
                          }
                          disabled={t.id == null}
                          className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-industrial-300 disabled:opacity-30"
                          title="Inspect / Details"
                        >
                          <Eye size={14} />
                        </button>
                        <button
                          onClick={() =>
                            t.isCalculated
                              ? (setEditingCalc(t), setCalcModalOpen(true))
                              : openEdit(t)
                          }
                          className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-white"
                          title="Edit"
                        >
                          <Edit size={14} />
                        </button>
                        {!t.isCalculated && t.writable && t.id != null && (
                          <button
                            onClick={() => openForce(t)}
                            className="p-1 rounded hover:bg-amber-900/40 text-gray-400 hover:text-amber-400"
                            title="Değer zorla / kontrol komutu gönder"
                          >
                            <Zap size={14} />
                          </button>
                        )}
                        <button
                          onClick={() => setDeleteTarget(t)}
                          className="p-1 rounded hover:bg-red-900/40 text-gray-400 hover:text-red-400"
                          title="Delete"
                        >
                          <Trash2 size={14} />
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        {/* Pagination */}
        {totalPages > 1 && (
          <div className="px-4 py-2 border-t border-gray-800 flex items-center justify-between text-xs text-gray-500">
            <span>
              {filtered.length} tag{filtered.length !== 1 ? "s" : ""} — page{" "}
              {page + 1} of {totalPages}
            </span>
            <div className="flex gap-1">
              <button
                onClick={() => setPage((p) => Math.max(0, p - 1))}
                disabled={page === 0}
                className="p-1 rounded hover:bg-gray-800 disabled:opacity-40"
              >
                <ChevronLeft size={14} />
              </button>
              <button
                onClick={() => setPage((p) => Math.min(totalPages - 1, p + 1))}
                disabled={page >= totalPages - 1}
                className="p-1 rounded hover:bg-gray-800 disabled:opacity-40"
              >
                <ChevronRight size={14} />
              </button>
            </div>
          </div>
        )}
          </div>
        </div>
      </div>

      {/* ----------- Modal ----------- */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-lg mx-4 max-h-[90vh] overflow-y-auto">
            <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
              <h3 className="text-sm font-semibold text-white">
                {editingTag.id != null ? "Edit Tag" : "Create Tag"}
              </h3>
              <button
                onClick={() => setModalOpen(false)}
                className="text-gray-500 hover:text-white"
              >
                <X size={16} />
              </button>
            </div>
            <div className="p-4 space-y-3">
              {error && (
                <div role="alert" className="rounded border border-red-800 bg-red-950/40 px-3 py-2 text-xs text-red-300">
                  {error}
                </div>
              )}
              <Field
                label="Tag ID"
                value={editingTag.tagId}
                onChange={(v) => setEditingTag((t) => ({ ...t, tagId: v }))}
              />
              <Field
                label="Tag Name"
                value={editingTag.name}
                onChange={(v) => setEditingTag((t) => ({ ...t, name: v }))}
              />
              <Field
                label="Description"
                value={editingTag.description}
                onChange={(v) =>
                  setEditingTag((t) => ({ ...t, description: v }))
                }
              />
              <Field
                label="Address (NodeId / Register / Topic)"
                value={editingTag.address}
                onChange={(v) => setEditingTag((t) => ({ ...t, address: v }))}
              />
              <div className="grid grid-cols-3 gap-3">
                <Field label="Asset ID" value={editingTag.assetId ?? ""} onChange={(v) => setEditingTag((t) => ({ ...t, assetId: v || null }))} />
                <Field label="Industrial Device ID" value={editingTag.deviceId ?? ""} onChange={(v) => setEditingTag((t) => ({ ...t, deviceId: v || null }))} />
                <Field label="Semantic Role" value={editingTag.semanticRole ?? ""} onChange={(v) => setEditingTag((t) => ({ ...t, semanticRole: v || null }))} />
              </div>
              <div className="grid grid-cols-2 gap-3">
                <label className="block text-sm">
                  <span className="text-gray-400 text-xs">
                    Adapter / Device Instance
                  </span>
                  <select
                    value={editingTag.adapterInstance}
                    onChange={(e) => {
                      const id = e.target.value;
                      const a = adapters.find((x) => x.id === id);
                      setEditingTag((t) => ({
                        ...t,
                        adapterInstance: id,
                        protocol: a ? protocolFromAdapter(a.protocol) : t.protocol,
                      }));
                    }}
                    className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
                  >
                    {/* Var olan bağlama listede yoksa yine de göster (silinmiş cihaz). */}
                    {editingTag.adapterInstance &&
                      !adapters.some((a) => a.id === editingTag.adapterInstance) && (
                        <option value={editingTag.adapterInstance}>
                          {editingTag.adapterInstance}
                        </option>
                      )}
                    {adapters.length === 0 && !editingTag.adapterInstance && (
                      <option value="">— No adapters configured —</option>
                    )}
                    {adapters.map((a) => (
                      <option key={a.id} value={a.id}>
                        {a.name ? `${a.name} (${a.id})` : a.id}
                      </option>
                    ))}
                  </select>
                </label>
                <Select
                  label="Data Type"
                  value={editingTag.dataType}
                  options={DATA_TYPE_OPTIONS}
                  onChange={(v) => setEditingTag((t) => ({ ...t, dataType: v }))}
                />
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field
                  label="Unit"
                  value={editingTag.unit}
                  onChange={(v) => setEditingTag((t) => ({ ...t, unit: v }))}
                />
                <Field
                  label="Protocol (from adapter)"
                  value={editingTag.protocol}
                  onChange={() => {}}
                />
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field
                  label="Scan Rate (ms, 0 = adapter default)"
                  value={String(editingTag.scanRateMs)}
                  onChange={(v) =>
                    setEditingTag((t) => ({ ...t, scanRateMs: Number(v) || 0 }))
                  }
                  type="number"
                />
                <Field
                  label="Deadband (0 = global default)"
                  value={String(editingTag.deadband)}
                  onChange={(v) =>
                    setEditingTag((t) => ({ ...t, deadband: Number(v) || 0 }))
                  }
                  type="number"
                />
              </div>

              {/* Ölçekleme (raw → engineering) — opsiyonel */}
              <div className="grid grid-cols-4 gap-2">
                {(
                  [
                    ["Raw Min", "rawMin"],
                    ["Raw Max", "rawMax"],
                    ["Scaled Min", "scaledMin"],
                    ["Scaled Max", "scaledMax"],
                  ] as const
                ).map(([label, key]) => (
                  <Field
                    key={key}
                    label={label}
                    type="number"
                    value={
                      editingTag[key] != null ? String(editingTag[key]) : ""
                    }
                    onChange={(v) =>
                      setEditingTag((t) => ({
                        ...t,
                        [key]: v === "" ? null : Number(v),
                      }))
                    }
                  />
                ))}
              </div>

              <label className="flex items-center gap-2 text-sm text-gray-300">
                <input
                  type="checkbox"
                  checked={editingTag.enabled}
                  onChange={(e) =>
                    setEditingTag((t) => ({ ...t, enabled: e.target.checked }))
                  }
                  className="rounded bg-gray-800 border-gray-600"
                />
                Enabled (collect data for this tag)
              </label>
            </div>
            <div className="px-4 py-3 border-t border-gray-800 flex justify-end gap-2">
              <button
                type="button"
                onClick={() => setModalOpen(false)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button
                type="button"
                onClick={handleSave}
                disabled={saving}
                className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
              >
                {saving && <Loader2 size={12} className="animate-spin" />}
                Save
              </button>
            </div>
          </div>
        </div>
      )}

      {/* ----------- Calculated Tag Modal ----------- */}
      {calcModalOpen && (
        <CalculatedTagModal
          editing={editingCalc}
          tags={tags}
          onClose={() => { setCalcModalOpen(false); setEditingCalc(null); }}
          onSaved={async () => {
            setCalcModalOpen(false);
            setEditingCalc(null);
            await load();
          }}
        />
      )}

      {/* ----------- Discovery Modal ----------- */}
      <DiscoveryModal
        open={discoveryOpen}
        onClose={() => setDiscoveryOpen(false)}
        onImported={load}
      />

      {/* ----------- Delete Confirmation ----------- */}
      {deleteTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm mx-4 p-6 text-center">
            <Trash2 size={32} className="mx-auto text-red-400 mb-3" />
            <p className="text-gray-200 text-sm mb-1">Delete this tag?</p>
            <p className="text-gray-500 text-xs font-mono break-all mb-4">
              {deleteTarget.tagId}
            </p>
            <div className="flex justify-center gap-3">
              <button
                onClick={() => setDeleteTarget(null)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button
                onClick={confirmDelete}
                className="px-4 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600"
              >
                Delete
              </button>
            </div>
          </div>
        </div>
      )}

      {/* ----------- Değer Zorlama (Force / Simulate) ----------- */}
      {forceTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm mx-4 p-6">
            <div className="flex items-center gap-2 mb-3">
              <Zap size={20} className="text-amber-400" />
              <h3 className="text-gray-100 text-sm font-semibold">
                Değer Zorla / Kontrol Komutu
              </h3>
            </div>
            <p className="text-gray-500 text-xs font-mono break-all mb-1">
              {forceTarget.tagId}
            </p>
            <p className="text-gray-500 text-[11px] mb-4">
              Bu değer sunucu tarafı Select-Before-Operate ile yazılır ve denetim
              günlüğüne kaydedilir{forceTarget.unit ? ` · ${forceTarget.unit}` : ""}.
            </p>
            <input
              type="number"
              step="any"
              autoFocus
              value={forceValue}
              onChange={(e) => setForceValue(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter" && !forcing) submitForce();
              }}
              placeholder="Yazılacak sayısal değer"
              className="w-full px-3 py-2 rounded bg-gray-950 border border-gray-700 text-gray-100 text-sm font-mono focus:outline-none focus:border-amber-600"
            />
            {forceMsg && (
              <p
                className={`mt-3 text-xs ${
                  forceMsg.ok ? "text-emerald-400" : "text-red-400"
                }`}
              >
                {forceMsg.text}
              </p>
            )}
            <div className="flex justify-end gap-3 mt-5">
              <button
                onClick={() => setForceTarget(null)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                {forceMsg?.ok ? "Kapat" : "İptal"}
              </button>
              <button
                onClick={submitForce}
                disabled={forcing}
                className="px-4 py-1.5 rounded text-xs bg-amber-700 text-white hover:bg-amber-600 disabled:opacity-50 flex items-center gap-1.5"
              >
                {forcing && <Loader2 size={12} className="animate-spin" />}
                Yaz
              </button>
            </div>
          </div>
        </div>
      )}

      {/* ----------- Floating Bulk Toolbar ----------- */}
      {selected.size > 0 && (
        <div className="fixed bottom-6 left-1/2 -translate-x-1/2 z-40 flex items-center gap-3 px-4 py-2.5 rounded-lg bg-gray-900 border border-gray-700 shadow-2xl">
          <span className="text-sm text-gray-200">
            {selected.size} tag{selected.size !== 1 ? "s" : ""} selected
          </span>
          <button
            onClick={clearSelection}
            className="px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
          >
            Clear
          </button>

          {/* Toplu düzenleme (Supervisor+): etkinleştir / pasifleştir / adaptör yeniden ata */}
          <button
            onClick={() => runBulkUpdate({ enabled: true })}
            disabled={bulkBusy}
            className="px-3 py-1.5 rounded text-xs bg-emerald-800/70 text-emerald-100 hover:bg-emerald-700 disabled:opacity-50"
          >
            Enable
          </button>
          <button
            onClick={() => runBulkUpdate({ enabled: false })}
            disabled={bulkBusy}
            className="px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 disabled:opacity-50"
          >
            Disable
          </button>
          <select
            disabled={bulkBusy}
            value=""
            onChange={(e) => {
              const v = e.target.value;
              if (v) runBulkUpdate({ adapterInstance: v });
            }}
            title="Reassign selected tags to an adapter/device"
            className="px-2 py-1.5 rounded text-xs bg-gray-800 border border-gray-700 text-gray-300 disabled:opacity-50"
          >
            <option value="">Reassign adapter…</option>
            {adapters.map((a) => (
              <option key={a.id} value={a.id}>
                {a.name || a.id}
              </option>
            ))}
          </select>

          {bulkBusy && <Loader2 size={14} className="animate-spin text-gray-400" />}

          <button
            onClick={() => setBulkDeleteOpen(true)}
            disabled={bulkBusy}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600 disabled:opacity-50"
          >
            <Trash2 size={14} /> Delete Selected ({selected.size})
          </button>
        </div>
      )}

      {/* ----------- Bulk Delete Confirmation ----------- */}
      {bulkDeleteOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm mx-4 p-6 text-center">
            <Trash2 size={32} className="mx-auto text-red-400 mb-3" />
            <p className="text-gray-200 text-sm mb-1">
              Delete {selected.size} selected tag
              {selected.size !== 1 ? "s" : ""}?
            </p>
            <p className="text-gray-500 text-xs mb-4">
              This action cannot be undone.
            </p>
            <div className="flex justify-center gap-3">
              <button
                onClick={() => setBulkDeleteOpen(false)}
                disabled={bulkDeleting}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 disabled:opacity-50"
              >
                Cancel
              </button>
              <button
                onClick={confirmBulkDelete}
                disabled={bulkDeleting}
                className="px-4 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600 disabled:opacity-50 flex items-center gap-1.5"
              >
                {bulkDeleting && <Loader2 size={12} className="animate-spin" />}
                Delete
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

// ------- tiny form primitives -------
function Field({
  label,
  value,
  onChange,
  type = "text",
}: {
  label: string;
  value: string;
  onChange: (v: string) => void;
  type?: string;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <input
        type={type}
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
      />
    </label>
  );
}

function Select({
  label,
  value,
  options,
  onChange,
}: {
  label: string;
  value: string;
  options: string[];
  onChange: (v: string) => void;
}) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <select
        value={value}
        onChange={(e) => onChange(e.target.value)}
        className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
      >
        {options.map((o) => (
          <option key={o} value={o}>
            {o}
          </option>
        ))}
      </select>
    </label>
  );
}
