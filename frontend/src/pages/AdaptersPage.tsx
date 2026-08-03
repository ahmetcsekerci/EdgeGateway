import { useEffect, useState, useCallback } from "react";
import { getRuntimeConfig, updateRuntimeConfig } from "@/api/client";
import type { RuntimeConfig, AdapterConfiguration } from "@/api/types";
import { Cable, Plus, Trash2, Loader2, X, Play, Square } from "lucide-react";

const ADAPTER_TYPES = ["ModbusTcp", "OPCUa", "MQTT"];

const emptyAdapter: AdapterConfiguration = {
  instanceName: "",
  adapterType: "ModbusTcp",
  parameters: {},
  tags: [],
  autoStart: true,
};

export default function AdaptersPage() {
  const [config, setConfig] = useState<RuntimeConfig | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Modal
  const [modalOpen, setModalOpen] = useState(false);
  const [editAdapter, setEditAdapter] =
    useState<AdapterConfiguration>(emptyAdapter);
  const [paramJson, setParamJson] = useState("{}");

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const c = await getRuntimeConfig();
      setConfig(c);
    } catch {
      // ignore — adapters managed through runtime config
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  const saveConfig = async (updated: RuntimeConfig) => {
    setSaving(true);
    setError(null);
    try {
      await updateRuntimeConfig(updated);
      setConfig(updated);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Save failed");
    } finally {
      setSaving(false);
    }
  };

  // --------- CRUD ---------
  const openCreate = () => {
    setEditAdapter({ ...emptyAdapter, instanceName: `adapter-${Date.now()}` });
    setParamJson("{}");
    setModalOpen(true);
  };

  const openEdit = (a: AdapterConfiguration) => {
    setEditAdapter({ ...a });
    setParamJson(JSON.stringify(a.parameters ?? {}, null, 2));
    setModalOpen(true);
  };

  const handleSaveAdapter = async () => {
    let params: Record<string, unknown> = {};
    try {
      params = JSON.parse(paramJson);
    } catch {
      setError("Invalid JSON in parameters");
      return;
    }

    const updatedAdapter: AdapterConfiguration = {
      ...editAdapter,
      parameters: params,
    };
    const current = config;
    if (!current) return;

    let adapters: AdapterConfiguration[];
    const idx = current.adapters.findIndex(
      (a) => a.instanceName === editAdapter.instanceName,
    );
    if (idx >= 0) {
      adapters = [...current.adapters];
      adapters[idx] = updatedAdapter;
    } else {
      adapters = [...current.adapters, updatedAdapter];
    }

    await saveConfig({ ...current, adapters });
    setModalOpen(false);
  };

  const handleDelete = async (instanceName: string) => {
    if (!config) return;
    const adapters = config.adapters.filter(
      (a) => a.instanceName !== instanceName,
    );
    await saveConfig({ ...config, adapters });
  };

  const handleToggleAutoStart = async (
    instanceName: string,
    autoStart: boolean,
  ) => {
    if (!config) return;
    const adapters = config.adapters.map((a) =>
      a.instanceName === instanceName ? { ...a, autoStart } : a,
    );
    await saveConfig({ ...config, adapters });
  };

  if (loading) {
    return (
      <div className="flex items-center justify-center h-40 text-gray-500 gap-2">
        <Loader2 size={16} className="animate-spin" /> Loading adapters...
      </div>
    );
  }

  const adapters = config?.adapters ?? [];

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Cable size={20} className="text-industrial-500" />
          Protocol Adapters
        </h2>
        <button
          onClick={openCreate}
          className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
        >
          <Plus size={14} /> Add Adapter
        </button>
      </div>

      {error && (
        <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
          <span>{error}</span>
          <button onClick={() => setError(null)} className="hover:text-white">
            <X size={14} />
          </button>
        </div>
      )}

      {adapters.length === 0 ? (
        <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-12 text-center text-gray-500">
          No protocol adapters configured. Add one to start ingesting PLC/device
          data.
        </div>
      ) : (
        <div className="grid gap-3">
          {adapters.map((a) => (
            <div
              key={a.instanceName}
              className="bg-gray-900 border border-gray-800 rounded-lg p-4 flex flex-col sm:flex-row sm:items-center justify-between gap-3"
            >
              <div className="space-y-1 min-w-0">
                <div className="flex items-center gap-2">
                  <span className="text-white font-mono text-sm font-semibold">
                    {a.instanceName}
                  </span>
                  <span className="text-xs px-2 py-0.5 rounded bg-gray-800 text-gray-400">
                    {a.adapterType}
                  </span>
                  <span
                    className={`text-xs px-2 py-0.5 rounded-full ${
                      a.autoStart
                        ? "bg-green-900/50 text-green-400 border border-green-800"
                        : "bg-gray-800 text-gray-500 border border-gray-700"
                    }`}
                  >
                    {a.autoStart ? "Auto-Start" : "Manual"}
                  </span>
                </div>
                <div className="text-xs text-gray-500">
                  {a.tags?.length ?? 0} tags &middot;{" "}
                  {a.parameters && Object.keys(a.parameters).length > 0
                    ? `${Object.keys(a.parameters).length} params`
                    : "no params"}
                </div>
              </div>
              <div className="flex gap-1.5 shrink-0">
                <button
                  onClick={() => openEdit(a)}
                  className="px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
                >
                  Edit
                </button>
                <button
                  onClick={() =>
                    handleToggleAutoStart(a.instanceName, !a.autoStart)
                  }
                  className={`px-3 py-1.5 rounded text-xs flex items-center gap-1 ${
                    a.autoStart
                      ? "bg-yellow-900/40 text-yellow-400 hover:bg-yellow-900/60"
                      : "bg-green-900/40 text-green-400 hover:bg-green-900/60"
                  }`}
                  title={
                    a.autoStart ? "Disable auto-start" : "Enable auto-start"
                  }
                >
                  {a.autoStart ? <Square size={12} /> : <Play size={12} />}
                  {a.autoStart ? "Disable" : "Enable"}
                </button>
                <button
                  onClick={() => handleDelete(a.instanceName)}
                  className="p-1.5 rounded text-gray-500 hover:text-red-400 hover:bg-red-900/30"
                  title="Delete adapter"
                >
                  <Trash2 size={14} />
                </button>
              </div>
            </div>
          ))}
        </div>
      )}

      {/* --------- Modal --------- */}
      {modalOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-lg mx-4 max-h-[90vh] overflow-y-auto">
            <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
              <h3 className="text-sm font-semibold text-white">
                {editAdapter.instanceName ? "Edit Adapter" : "Add Adapter"}
              </h3>
              <button
                onClick={() => setModalOpen(false)}
                className="text-gray-500 hover:text-white"
              >
                <X size={16} />
              </button>
            </div>
            <div className="p-4 space-y-3">
              <label className="block text-sm">
                <span className="text-gray-400 text-xs">Instance Name</span>
                <input
                  type="text"
                  value={editAdapter.instanceName}
                  onChange={(e) =>
                    setEditAdapter({
                      ...editAdapter,
                      instanceName: e.target.value,
                    })
                  }
                  className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
                />
              </label>
              <label className="block text-sm">
                <span className="text-gray-400 text-xs">Adapter Type</span>
                <select
                  value={editAdapter.adapterType}
                  onChange={(e) =>
                    setEditAdapter({
                      ...editAdapter,
                      adapterType: e.target.value,
                    })
                  }
                  className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none"
                >
                  {ADAPTER_TYPES.map((t) => (
                    <option key={t} value={t}>
                      {t}
                    </option>
                  ))}
                </select>
              </label>
              <label className="block text-sm">
                <span className="text-gray-400 text-xs">Parameters (JSON)</span>
                <textarea
                  value={paramJson}
                  onChange={(e) => setParamJson(e.target.value)}
                  rows={5}
                  className="mt-1 w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 font-mono focus:outline-none focus:border-industrial-600"
                />
              </label>
              <label className="flex items-center gap-2 text-sm text-gray-300">
                <input
                  type="checkbox"
                  checked={editAdapter.autoStart}
                  onChange={(e) =>
                    setEditAdapter({
                      ...editAdapter,
                      autoStart: e.target.checked,
                    })
                  }
                  className="rounded bg-gray-800 border-gray-600"
                />
                Auto-Start on Gateway Boot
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
                onClick={handleSaveAdapter}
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
    </div>
  );
}
