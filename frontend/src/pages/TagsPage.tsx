import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { getTags, createTag, deleteTag } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import {
  Plus,
  Search,
  Trash2,
  Edit,
  Upload,
  Download,
  ChevronLeft,
  ChevronRight,
  Loader2,
  X,
} from "lucide-react";
import * as XLSX from "xlsx";
import DiscoveryModal from "@/components/DiscoveryModal";

// --------- helpers ---------
const PAGE_SIZE = 15;

const emptyTag: TagDefinition = {
  tagId: "",
  tagName: "",
  description: "",
  dataType: "Float64",
  minValue: null,
  maxValue: null,
  deadband: null,
  deadbandType: "Absolute",
  isActive: true,
  metadata: null,
  createdAt: new Date().toISOString(),
  updatedAt: new Date().toISOString(),
};

// --------- Excel Template ---------
const TEMPLATE_HEADERS = [
  "tagId",
  "tagName",
  "description",
  "dataType",
  "minValue",
  "maxValue",
  "deadband",
  "deadbandType",
  "isActive",
];

// --------- Component ---------
export default function TagsPage() {
  const [tags, setTags] = useState<TagDefinition[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const [filterProtocol, setFilterProtocol] = useState("all");
  const [filterActive, setFilterActive] = useState<
    "all" | "active" | "inactive"
  >("all");
  const [page, setPage] = useState(0);
  const fileRef = useRef<HTMLInputElement>(null);

  // Modal state
  const [modalOpen, setModalOpen] = useState(false);
  const [editingTag, setEditingTag] = useState<TagDefinition>(emptyTag);
  const [saving, setSaving] = useState(false);

  // Delete confirm
  const [deleteTarget, setDeleteTarget] = useState<string | null>(null);

  // Discovery modal
  const [discoveryOpen, setDiscoveryOpen] = useState(false);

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

  // --------- filtered / paginated ---------
  const filtered = useMemo(() => {
    let list = tags;
    if (search) {
      const q = search.toLowerCase();
      list = list.filter(
        (t) =>
          t.tagId.toLowerCase().includes(q) ||
          t.tagName.toLowerCase().includes(q) ||
          t.description.toLowerCase().includes(q),
      );
    }
    if (filterActive === "active") list = list.filter((t) => t.isActive);
    if (filterActive === "inactive") list = list.filter((t) => !t.isActive);
    if (filterProtocol !== "all") {
      // Use metadata for protocol hint when available
      list = list.filter((t) => t.metadata?.["protocol"] === filterProtocol);
    }
    return list;
  }, [tags, search, filterActive, filterProtocol]);

  const totalPages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE));
  const paged = filtered.slice(page * PAGE_SIZE, (page + 1) * PAGE_SIZE);

  // --------- CRUD ---------
  const openCreate = () => {
    setEditingTag({
      ...emptyTag,
      tagId: crypto.randomUUID(),
      updatedAt: new Date().toISOString(),
    });
    setModalOpen(true);
  };

  const openEdit = (t: TagDefinition) => {
    setEditingTag({ ...t });
    setModalOpen(true);
  };

  const handleSave = async () => {
    setSaving(true);
    try {
      await createTag(editingTag);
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
    try {
      await deleteTag(deleteTarget);
      setDeleteTarget(null);
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Delete failed");
    }
  };

  // --------- Excel Import ---------
  const handleFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (!file) return;
    try {
      const wb = await file.arrayBuffer();
      const workbook = XLSX.read(wb, { type: "array" });
      const sheet = workbook.Sheets[workbook.SheetNames[0]];
      const rows = XLSX.utils.sheet_to_json<Record<string, unknown>>(sheet, {
        defval: "",
      });

      const imported: TagDefinition[] = rows.map((r) => ({
        tagId: String(r.tagId || crypto.randomUUID()),
        tagName: String(r.tagName || ""),
        description: String(r.description || ""),
        dataType: String(r.dataType || "Float64"),
        minValue:
          r.minValue !== "" && r.minValue != null ? Number(r.minValue) : null,
        maxValue:
          r.maxValue !== "" && r.maxValue != null ? Number(r.maxValue) : null,
        deadband:
          r.deadband !== "" && r.deadband != null ? Number(r.deadband) : null,
        deadbandType: String(r.deadbandType || "Absolute"),
        isActive: String(r.isActive).toLowerCase() !== "false",
        metadata: null,
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
      }));

      setSaving(true);
      let ok = 0;
      let fail = 0;
      for (const t of imported) {
        try {
          await createTag(t);
          ok++;
        } catch {
          fail++;
        }
      }
      await load();
      setSaving(false);
      if (fail) setError(`${ok} imported, ${fail} failed.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Excel parse failed");
    } finally {
      if (fileRef.current) fileRef.current.value = "";
    }
  };

  // --------- Excel Export ---------
  const handleExport = () => {
    const data = filtered.map((t) => ({
      tagId: t.tagId,
      tagName: t.tagName,
      description: t.description,
      dataType: t.dataType,
      minValue: t.minValue ?? "",
      maxValue: t.maxValue ?? "",
      deadband: t.deadband ?? "",
      deadbandType: t.deadbandType,
      isActive: t.isActive,
    }));
    const ws = XLSX.utils.json_to_sheet(data, { header: TEMPLATE_HEADERS });
    const wb = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(wb, ws, "Tags");
    XLSX.writeFile(wb, "edgegateway_tags.xlsx");
  };

  const downloadTemplate = () => {
    const ws = XLSX.utils.aoa_to_sheet([TEMPLATE_HEADERS]);
    const wb = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(wb, ws, "Template");
    XLSX.writeFile(wb, "tag_import_template.xlsx");
  };

  // --------- render ---------
  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white">Tag Management</h2>
        <div className="flex gap-2 flex-wrap">
          <button
            onClick={downloadTemplate}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <Download size={14} /> Template
          </button>
          <label className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700 cursor-pointer">
            <Upload size={14} /> Import Excel
            <input
              type="file"
              accept=".xlsx,.xls,.csv"
              ref={fileRef}
              onChange={handleFile}
              className="hidden"
            />
          </label>
          <button
            onClick={handleExport}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <Download size={14} /> Export
          </button>
          <button
            onClick={() => setDiscoveryOpen(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-300 hover:bg-industrial-600/30 border border-industrial-700"
          >
            <Search size={14} /> Scan Network
          </button>
          <button
            onClick={openCreate}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
          >
            <Plus size={14} /> New Tag
          </button>
        </div>
      </div>

      {/* Error */}
      {error && (
        <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
          <span>{error}</span>
          <button onClick={() => setError(null)} className="hover:text-white">
            <X size={14} />
          </button>
        </div>
      )}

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
          <option value="Modbus">Modbus</option>
          <option value="OPC-UA">OPC UA</option>
          <option value="MQTT">MQTT</option>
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
      </div>

      {/* Table */}
      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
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
                  <th className="px-4 py-2 font-medium w-10">#</th>
                  <th className="px-4 py-2 font-medium">Tag ID</th>
                  <th className="px-4 py-2 font-medium">Name</th>
                  <th className="px-4 py-2 font-medium">Type</th>
                  <th className="px-4 py-2 font-medium">Deadband</th>
                  <th className="px-4 py-2 font-medium">Status</th>
                  <th className="px-4 py-2 font-medium w-20">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {paged.map((t, i) => (
                  <tr key={t.tagId} className="hover:bg-gray-800/40">
                    <td className="px-4 py-2 text-gray-600">
                      {page * PAGE_SIZE + i + 1}
                    </td>
                    <td className="px-4 py-2 text-white font-mono text-xs">
                      {t.tagId}
                    </td>
                    <td className="px-4 py-2 text-gray-200">
                      {t.tagName || "—"}
                    </td>
                    <td className="px-4 py-2 text-gray-400 font-mono text-xs">
                      {t.dataType}
                    </td>
                    <td className="px-4 py-2 text-gray-400">
                      {t.deadband != null
                        ? `${t.deadband} (${t.deadbandType})`
                        : "—"}
                    </td>
                    <td className="px-4 py-2">
                      <span
                        className={`inline-block px-2 py-0.5 rounded-full text-xs font-medium ${
                          t.isActive
                            ? "bg-green-900/50 text-green-400 border border-green-800"
                            : "bg-gray-800 text-gray-500 border border-gray-700"
                        }`}
                      >
                        {t.isActive ? "Active" : "Inactive"}
                      </span>
                    </td>
                    <td className="px-4 py-2">
                      <div className="flex gap-1">
                        <button
                          onClick={() => openEdit(t)}
                          className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-white"
                          title="Edit"
                        >
                          <Edit size={14} />
                        </button>
                        <button
                          onClick={() => setDeleteTarget(t.tagId)}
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

      {/* ----------- Modal ----------- */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-lg mx-4 max-h-[90vh] overflow-y-auto">
            <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
              <h3 className="text-sm font-semibold text-white">
                {editingTag.tagId ? "Edit Tag" : "Create Tag"}
              </h3>
              <button
                onClick={() => setModalOpen(false)}
                className="text-gray-500 hover:text-white"
              >
                <X size={16} />
              </button>
            </div>
            <div className="p-4 space-y-3">
              <Field
                label="Tag ID"
                value={editingTag.tagId}
                onChange={(v) => setEditingTag((t) => ({ ...t, tagId: v }))}
              />
              <Field
                label="Tag Name"
                value={editingTag.tagName}
                onChange={(v) => setEditingTag((t) => ({ ...t, tagName: v }))}
              />
              <Field
                label="Description"
                value={editingTag.description}
                onChange={(v) =>
                  setEditingTag((t) => ({ ...t, description: v }))
                }
              />
              <Select
                label="Data Type"
                value={editingTag.dataType}
                options={[
                  "Float64",
                  "Float32",
                  "Int32",
                  "Int16",
                  "Boolean",
                  "String",
                ]}
                onChange={(v) => setEditingTag((t) => ({ ...t, dataType: v }))}
              />
              <div className="grid grid-cols-2 gap-3">
                <Field
                  label="Min Value"
                  value={
                    editingTag.minValue != null
                      ? String(editingTag.minValue)
                      : ""
                  }
                  onChange={(v) =>
                    setEditingTag((t) => ({
                      ...t,
                      minValue: v ? Number(v) : null,
                    }))
                  }
                  type="number"
                />
                <Field
                  label="Max Value"
                  value={
                    editingTag.maxValue != null
                      ? String(editingTag.maxValue)
                      : ""
                  }
                  onChange={(v) =>
                    setEditingTag((t) => ({
                      ...t,
                      maxValue: v ? Number(v) : null,
                    }))
                  }
                  type="number"
                />
              </div>
              <div className="grid grid-cols-2 gap-3">
                <Field
                  label="Deadband"
                  value={
                    editingTag.deadband != null
                      ? String(editingTag.deadband)
                      : ""
                  }
                  onChange={(v) =>
                    setEditingTag((t) => ({
                      ...t,
                      deadband: v ? Number(v) : null,
                    }))
                  }
                  type="number"
                />
                <Select
                  label="Deadband Type"
                  value={editingTag.deadbandType}
                  options={["Absolute", "Percent"]}
                  onChange={(v) =>
                    setEditingTag((t) => ({ ...t, deadbandType: v }))
                  }
                />
              </div>
              <label className="flex items-center gap-2 text-sm text-gray-300">
                <input
                  type="checkbox"
                  checked={editingTag.isActive}
                  onChange={(e) =>
                    setEditingTag((t) => ({ ...t, isActive: e.target.checked }))
                  }
                  className="rounded bg-gray-800 border-gray-600"
                />
                Active
              </label>
            </div>
            <div className="px-4 py-3 border-t border-gray-800 flex justify-end gap-2">
              <button
                onClick={() => setModalOpen(false)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button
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
              {deleteTarget}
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
