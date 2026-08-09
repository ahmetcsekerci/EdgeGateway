// =====================================================
// EdgeGateway — Multi-Device Adapter Management & Diagnostics
//
// Two tabs:
//   1) Devices & Connections — a dynamic grid of configured adapter instances
//      (N PLCs / Modbus meters / MQTT brokers) with "+ Add New Adapter", per-card
//      Test Connection / Edit / Delete / Reconnect, and live health.
//   2) Runtime Health & Diagnostics — live metrics table across every instance.
// =====================================================

import { useCallback, useEffect, useMemo, useState } from "react";
import {
  listAdapters,
  createAdapter,
  updateAdapter,
  deleteAdapter,
  reconnectAdapter,
  testAdapterConnection,
  ADAPTER_PROTOCOLS,
  type AdapterInstanceStatus,
  type AdapterInstanceRecord,
} from "@/api/adapters";
import { useToast } from "@/toast/ToastContext";
import AdapterTableView from "@/components/AdapterTableView";
import DiscoveryWizardModal from "@/components/DiscoveryWizardModal";
import {
  Cable,
  Loader2,
  RefreshCw,
  Radio,
  Cpu,
  Network,
  Plug,
  Activity,
  SlidersHorizontal,
  Plus,
  Pencil,
  Trash2,
  X,
  LayoutGrid,
  List,
  Search,
} from "lucide-react";

type ViewMode = "grid" | "table";
const VIEW_KEY = "edgegateway_adapter_view";

const SECURITY_POLICIES = ["None", "Basic256Sha256", "Aes128Sha256RsaOaep", "Aes256Sha256RsaPss"];
const AUTH_MODES = ["Anonymous", "User", "Certificate"];

type TabKey = "devices" | "health";

const PROTO_ICON: Record<string, typeof Radio> = {
  opcua: Radio,
  modbus: Cpu,
  mqtt: Network,
};
function protoKey(p: string): "opcua" | "modbus" | "mqtt" {
  const s = p.toLowerCase();
  if (s.includes("opc")) return "opcua";
  if (s.includes("modbus")) return "modbus";
  return "mqtt";
}
function protoLabel(p: string): string {
  return ADAPTER_PROTOCOLS.find((x) => x.value.toLowerCase() === p.toLowerCase())?.label ?? p;
}
function defaultPort(p: string): number {
  const k = protoKey(p);
  return k === "opcua" ? 4840 : k === "modbus" ? 502 : 1883;
}

const HEALTH_META: Record<string, { label: string; cls: string; dot: string }> = {
  Healthy: { label: "Healthy", cls: "text-green-400 border-green-800 bg-green-900/30", dot: "bg-green-400" },
  Degraded: { label: "Reconnecting", cls: "text-amber-400 border-amber-800 bg-amber-900/30", dot: "bg-amber-400" },
  Faulted: { label: "Faulted", cls: "text-red-400 border-red-800 bg-red-900/30", dot: "bg-red-400" },
  Stopped: { label: "Stopped", cls: "text-gray-400 border-gray-700 bg-gray-800/60", dot: "bg-gray-500" },
};

function HealthBadge({ health }: { health: string }) {
  const m = HEALTH_META[health] ?? HEALTH_META.Stopped;
  return (
    <span className={`inline-flex items-center gap-1.5 px-2 py-0.5 rounded-full text-xs font-medium border ${m.cls}`}>
      <span className={`w-1.5 h-1.5 rounded-full ${m.dot}`} />
      {m.label}
    </span>
  );
}

export default function AdaptersPage() {
  const { addToast } = useToast();
  const [tab, setTab] = useState<TabKey>("devices");
  const [items, setItems] = useState<AdapterInstanceStatus[]>([]);
  const [loading, setLoading] = useState(true);
  const [testing, setTesting] = useState<string | null>(null);
  const [reconnecting, setReconnecting] = useState<string | null>(null);
  const [editing, setEditing] = useState<AdapterInstanceRecord | null>(null);
  const [creating, setCreating] = useState(false);
  const [discoverOpen, setDiscoverOpen] = useState(false);
  const [deleteTarget, setDeleteTarget] = useState<AdapterInstanceRecord | null>(null);
  const [viewMode, setViewMode] = useState<ViewMode>(
    () => (localStorage.getItem(VIEW_KEY) as ViewMode) || "grid",
  );
  const setView = (v: ViewMode) => {
    setViewMode(v);
    localStorage.setItem(VIEW_KEY, v);
  };

  const load = useCallback(async () => {
    try {
      setItems(await listAdapters());
    } catch (e) {
      addToast("error", "Failed to load adapters", e instanceof Error ? e.message : "Error");
    } finally {
      setLoading(false);
    }
  }, [addToast]);

  useEffect(() => {
    load();
    const iv = setInterval(load, 5000);
    return () => clearInterval(iv);
  }, [load]);

  const test = useCallback(
    async (r: AdapterInstanceRecord) => {
      setTesting(r.id);
      try {
        const res = await testAdapterConnection({
          protocol: r.protocol,
          host: r.host,
          port: r.port,
        });
        addToast(res.success ? "success" : "error", res.success ? "Connection OK" : "Connection failed", res.message);
      } catch (e) {
        addToast("error", "Probe error", e instanceof Error ? e.message : "Error");
      } finally {
        setTesting(null);
      }
    },
    [addToast],
  );

  const reconnect = useCallback(
    async (id: string) => {
      setReconnecting(id);
      try {
        const res = await reconnectAdapter(id);
        addToast("success", "Reconnect triggered", `${res.instance} → ${res.health}`);
        await load();
      } catch (e) {
        addToast("error", "Reconnect failed", e instanceof Error ? e.message : "Error");
      } finally {
        setReconnecting(null);
      }
    },
    [addToast, load],
  );

  const confirmDelete = useCallback(async () => {
    if (!deleteTarget) return;
    try {
      await deleteAdapter(deleteTarget.id);
      addToast("success", "Adapter deleted", `'${deleteTarget.name || deleteTarget.id}' removed.`);
      setDeleteTarget(null);
      await load();
    } catch (e) {
      addToast("error", "Delete failed", e instanceof Error ? e.message : "Error");
    }
  }, [deleteTarget, addToast, load]);

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <h2 className="text-xl font-semibold text-white flex items-center gap-2">
          <Cable size={20} className="text-industrial-500" />
          Protocol Adapters &amp; Devices
        </h2>
        <div className="flex gap-2 flex-wrap items-center">
          {tab === "devices" && (
            <div className="flex rounded-md overflow-hidden border border-gray-700" title="View mode">
              <button
                onClick={() => setView("grid")}
                className={`p-1.5 ${viewMode === "grid" ? "bg-industrial-600 text-white" : "bg-gray-900 text-gray-400 hover:text-gray-200"}`}
                title="Grid view"
              >
                <LayoutGrid size={14} />
              </button>
              <button
                onClick={() => setView("table")}
                className={`p-1.5 ${viewMode === "table" ? "bg-industrial-600 text-white" : "bg-gray-900 text-gray-400 hover:text-gray-200"}`}
                title="Table view"
              >
                <List size={14} />
              </button>
            </div>
          )}
          <button
            onClick={load}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <RefreshCw size={14} /> Refresh
          </button>
          <button
            onClick={() => setDiscoverOpen(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-200 hover:bg-industrial-600/30 border border-industrial-700"
          >
            <Search size={14} /> Discover Devices
          </button>
          <button
            onClick={() => setCreating(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
          >
            <Plus size={14} /> Add New Adapter
          </button>
        </div>
      </div>

      {/* Tabs */}
      <div className="flex gap-1 border-b border-gray-800">
        {(
          [
            ["devices", "Devices & Connections", SlidersHorizontal],
            ["health", "Runtime Health & Diagnostics", Activity],
          ] as const
        ).map(([key, label, Icon]) => (
          <button
            key={key}
            onClick={() => setTab(key)}
            className={`flex items-center gap-1.5 px-4 py-2 text-xs font-medium border-b-2 -mb-px transition-colors ${
              tab === key ? "border-industrial-500 text-white" : "border-transparent text-gray-500 hover:text-gray-300"
            }`}
          >
            <Icon size={14} /> {label}
          </button>
        ))}
      </div>

      {loading ? (
        <div className="flex items-center justify-center h-40 text-gray-500 gap-2">
          <Loader2 size={16} className="animate-spin" /> Loading adapters…
        </div>
      ) : tab === "devices" ? (
        viewMode === "table" ? (
          <AdapterTableView
            items={items}
            testing={testing}
            reconnecting={reconnecting}
            onTest={test}
            onReconnect={reconnect}
            onEdit={setEditing}
            onDelete={setDeleteTarget}
          />
        ) : (
          <DevicesTab
            items={items}
            testing={testing}
            reconnecting={reconnecting}
            onTest={test}
            onReconnect={reconnect}
            onEdit={setEditing}
            onDelete={setDeleteTarget}
            onAdd={() => setCreating(true)}
          />
        )
      ) : (
        <HealthTab items={items} reconnecting={reconnecting} onReconnect={reconnect} />
      )}

      {(creating || editing) && (
        <AdapterModal
          initial={editing}
          onClose={() => {
            setCreating(false);
            setEditing(null);
          }}
          onSaved={async () => {
            setCreating(false);
            setEditing(null);
            await load();
          }}
        />
      )}

      {discoverOpen && (
        <DiscoveryWizardModal
          onClose={() => setDiscoverOpen(false)}
          onProvisioned={async () => {
            setDiscoverOpen(false);
            await load();
          }}
        />
      )}

      {deleteTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
          <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm p-6 text-center">
            <Trash2 size={30} className="mx-auto text-red-400 mb-3" />
            <p className="text-gray-200 text-sm mb-1">Delete this adapter device?</p>
            <p className="text-gray-500 text-xs font-mono mb-4">{deleteTarget.id}</p>
            <div className="flex justify-center gap-3">
              <button
                onClick={() => setDeleteTarget(null)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button onClick={confirmDelete} className="px-4 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600">
                Delete
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

// ─────────────────────────────── Devices grid

function DevicesTab({
  items,
  testing,
  reconnecting,
  onTest,
  onReconnect,
  onEdit,
  onDelete,
  onAdd,
}: {
  items: AdapterInstanceStatus[];
  testing: string | null;
  reconnecting: string | null;
  onTest: (r: AdapterInstanceRecord) => void;
  onReconnect: (id: string) => void;
  onEdit: (r: AdapterInstanceRecord) => void;
  onDelete: (r: AdapterInstanceRecord) => void;
  onAdd: () => void;
}) {
  return (
    <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-4">
      {items.map((it) => (
        <DeviceCard
          key={it.instance.id}
          status={it}
          testing={testing === it.instance.id}
          reconnecting={reconnecting === it.instance.id}
          onTest={() => onTest(it.instance)}
          onReconnect={() => onReconnect(it.instance.id)}
          onEdit={() => onEdit(it.instance)}
          onDelete={() => onDelete(it.instance)}
        />
      ))}
      <button
        onClick={onAdd}
        className="min-h-[12rem] rounded-lg border-2 border-dashed border-gray-700 hover:border-industrial-600 text-gray-500 hover:text-industrial-300 flex flex-col items-center justify-center gap-2 transition-colors"
      >
        <Plus size={24} />
        <span className="text-sm font-medium">Add New Device / Adapter</span>
      </button>
    </div>
  );
}

function DeviceCard({
  status,
  testing,
  reconnecting,
  onTest,
  onReconnect,
  onEdit,
  onDelete,
}: {
  status: AdapterInstanceStatus;
  testing: boolean;
  reconnecting: boolean;
  onTest: () => void;
  onReconnect: () => void;
  onEdit: () => void;
  onDelete: () => void;
}) {
  const r = status.instance;
  const Icon = PROTO_ICON[protoKey(r.protocol)] ?? Plug;
  const total = status.successfulReadCount + status.failedReadCount;
  const errRate = total > 0 ? (status.failedReadCount / total) * 100 : 0;

  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg flex flex-col">
      <div className="px-4 py-3 border-b border-gray-800 flex items-center gap-2.5">
        <div className="p-1.5 rounded bg-industrial-600/20 text-industrial-300">
          <Icon size={16} />
        </div>
        <div className="min-w-0 flex-1">
          <h3 className="text-sm font-semibold text-white leading-tight truncate">{r.name || r.id}</h3>
          <p className="text-[11px] text-gray-500 font-mono truncate">
            {r.id} · {protoLabel(r.protocol)}
          </p>
        </div>
        <HealthBadge health={status.health} />
      </div>

      <div className="p-4 space-y-2 flex-1 text-xs">
        <Row label="Endpoint" value={`${r.host}:${r.port}`} mono />
        {protoKey(r.protocol) === "modbus" && <Row label="Slave / Unit ID" value={String(r.slaveId)} />}
        {protoKey(r.protocol) === "mqtt" && <Row label="Topic Filter" value={r.topicFilter || "#"} mono />}
        {protoKey(r.protocol) === "opcua" && <Row label="Security" value={r.securityPolicy} />}
        <Row label="Polling" value={`${r.pollingIntervalMs} ms`} />
        <Row label="Active Tags" value={String(status.subscribedTags)} />
        <Row
          label="Reads (OK / Fail)"
          value={`${status.successfulReadCount.toLocaleString()} / ${status.failedReadCount.toLocaleString()} · ${errRate.toFixed(1)}%`}
        />
      </div>

      <div className="px-3 py-2.5 border-t border-gray-800 flex items-center gap-1.5">
        <button
          onClick={onTest}
          disabled={testing}
          className="flex-1 flex items-center justify-center gap-1 px-2 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-200 hover:bg-industrial-600/30 border border-industrial-700 disabled:opacity-40"
        >
          {testing ? <Loader2 size={12} className="animate-spin" /> : <Plug size={12} />} Test
        </button>
        <button
          onClick={onReconnect}
          disabled={reconnecting}
          title="Force reconnect"
          className="px-2 py-1.5 rounded text-xs bg-gray-800 text-gray-200 hover:bg-gray-700 border border-gray-700 disabled:opacity-40"
        >
          {reconnecting ? <Loader2 size={12} className="animate-spin" /> : <RefreshCw size={12} />}
        </button>
        <button
          onClick={onEdit}
          title="Edit"
          className="px-2 py-1.5 rounded text-xs bg-gray-800 text-gray-200 hover:bg-gray-700 border border-gray-700"
        >
          <Pencil size={12} />
        </button>
        <button
          onClick={onDelete}
          title="Delete"
          className="px-2 py-1.5 rounded text-xs bg-gray-800 text-gray-400 hover:bg-red-900/40 hover:text-red-400 border border-gray-700"
        >
          <Trash2 size={12} />
        </button>
      </div>
    </div>
  );
}

function Row({ label, value, mono }: { label: string; value: string; mono?: boolean }) {
  return (
    <div className="flex items-baseline justify-between gap-2">
      <span className="text-gray-500">{label}</span>
      <span className={`text-gray-200 truncate ${mono ? "font-mono text-[11px]" : ""}`} title={value}>
        {value}
      </span>
    </div>
  );
}

// ─────────────────────────────── Add / Edit modal

function AdapterModal({
  initial,
  onClose,
  onSaved,
}: {
  initial: AdapterInstanceRecord | null;
  onClose: () => void;
  onSaved: () => void;
}) {
  const { addToast } = useToast();
  const isEdit = !!initial;
  const [form, setForm] = useState<AdapterInstanceRecord>(
    initial ?? {
      id: "",
      name: "",
      protocol: "ModbusTcp",
      host: "",
      port: 502,
      slaveId: 1,
      pollingIntervalMs: 1000,
      enabled: true,
      securityPolicy: "None",
      authMode: "Anonymous",
      topicFilter: "#",
    },
  );
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const pk = protoKey(form.protocol);

  const set = <K extends keyof AdapterInstanceRecord>(k: K, v: AdapterInstanceRecord[K]) =>
    setForm((f) => ({ ...f, [k]: v }));

  const changeProtocol = (proto: string) => {
    setForm((f) => ({
      ...f,
      protocol: proto,
      port: f.port === 0 || !isEdit ? defaultPort(proto) : f.port,
    }));
  };

  const test = async () => {
    if (!form.host.trim()) {
      addToast("warning", "Host required", "Enter a host/IP before testing.");
      return;
    }
    setTesting(true);
    try {
      const res = await testAdapterConnection({ protocol: form.protocol, host: form.host, port: form.port });
      addToast(res.success ? "success" : "error", res.success ? "Connection OK" : "Connection failed", res.message);
    } catch (e) {
      addToast("error", "Probe error", e instanceof Error ? e.message : "Error");
    } finally {
      setTesting(false);
    }
  };

  const save = async () => {
    if (!form.host.trim()) {
      addToast("warning", "Host required", "Enter a host/IP.");
      return;
    }
    setSaving(true);
    try {
      if (isEdit) {
        await updateAdapter(form.id, form);
        addToast("success", "Adapter updated", `'${form.name || form.id}' saved.`);
      } else {
        const created = await createAdapter(form);
        addToast("success", "Adapter created", `'${created.name || created.id}' added.`);
      }
      onSaved();
    } catch (e) {
      addToast("error", isEdit ? "Update failed" : "Create failed", e instanceof Error ? e.message : "Error");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-lg max-h-[90vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800 sticky top-0 bg-gray-900">
          <h3 className="text-sm font-semibold text-white">
            {isEdit ? "Edit Adapter Device" : "Add New Adapter Device"}
          </h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white">
            <X size={16} />
          </button>
        </div>
        <div className="p-4 space-y-3">
          <Field label="Protocol Type">
            <select
              className={inputCls}
              value={form.protocol}
              onChange={(e) => changeProtocol(e.target.value)}
              disabled={isEdit}
            >
              {ADAPTER_PROTOCOLS.map((p) => (
                <option key={p.value} value={p.value}>
                  {p.label}
                </option>
              ))}
            </select>
          </Field>
          <div className="grid grid-cols-2 gap-3">
            <Field label="Adapter ID (device key)">
              <input
                className={`${inputCls} font-mono text-xs`}
                value={form.id}
                onChange={(e) => set("id", e.target.value)}
                placeholder="e.g. modbus-meter-1"
                disabled={isEdit}
              />
            </Field>
            <Field label="Display Name">
              <input
                className={inputCls}
                value={form.name}
                onChange={(e) => set("name", e.target.value)}
                placeholder="Boiler Room Meter"
              />
            </Field>
          </div>
          <div className="grid grid-cols-[1fr_7rem] gap-3">
            <Field label="Host / IP">
              <input
                className={`${inputCls} font-mono text-xs`}
                value={form.host}
                onChange={(e) => set("host", e.target.value)}
                placeholder={pk === "opcua" ? "opc-plc or 10.0.0.55" : "10.0.0.55"}
              />
            </Field>
            <Field label="Port">
              <input
                type="number"
                className={inputCls}
                value={form.port}
                onChange={(e) => set("port", Number(e.target.value))}
              />
            </Field>
          </div>

          {pk === "modbus" && (
            <div className="grid grid-cols-2 gap-3">
              <Field label="Slave / Unit ID">
                <input
                  type="number"
                  className={inputCls}
                  value={form.slaveId}
                  onChange={(e) => set("slaveId", Number(e.target.value))}
                />
              </Field>
              <Field label="Polling Interval (ms)">
                <input
                  type="number"
                  className={inputCls}
                  value={form.pollingIntervalMs}
                  onChange={(e) => set("pollingIntervalMs", Number(e.target.value))}
                />
              </Field>
            </div>
          )}

          {pk === "opcua" && (
            <div className="grid grid-cols-2 gap-3">
              <Field label="Security Policy">
                <select
                  className={inputCls}
                  value={form.securityPolicy}
                  onChange={(e) => set("securityPolicy", e.target.value)}
                >
                  {SECURITY_POLICIES.map((s) => (
                    <option key={s} value={s}>
                      {s}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Authentication Mode">
                <select className={inputCls} value={form.authMode} onChange={(e) => set("authMode", e.target.value)}>
                  {AUTH_MODES.map((m) => (
                    <option key={m} value={m}>
                      {m}
                    </option>
                  ))}
                </select>
              </Field>
            </div>
          )}

          {pk === "mqtt" && (
            <Field label="Topic Filter">
              <input
                className={`${inputCls} font-mono text-xs`}
                value={form.topicFilter}
                onChange={(e) => set("topicFilter", e.target.value)}
                placeholder="plant/#"
              />
            </Field>
          )}

          {pk !== "modbus" && (
            <Field label="Polling / Publishing Interval (ms)">
              <input
                type="number"
                className={inputCls}
                value={form.pollingIntervalMs}
                onChange={(e) => set("pollingIntervalMs", Number(e.target.value))}
              />
            </Field>
          )}

          <label className="flex items-center gap-2 text-sm text-gray-300">
            <input
              type="checkbox"
              checked={form.enabled}
              onChange={(e) => set("enabled", e.target.checked)}
              className="rounded bg-gray-800 border-gray-600"
            />
            Enabled (auto-start &amp; poll this device)
          </label>
        </div>
        <div className="px-4 py-3 border-t border-gray-800 flex items-center justify-between gap-2">
          <button
            onClick={test}
            disabled={testing}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600/20 text-industrial-200 hover:bg-industrial-600/30 border border-industrial-700 disabled:opacity-40"
          >
            {testing ? <Loader2 size={12} className="animate-spin" /> : <Plug size={12} />} Test Connection
          </button>
          <div className="flex gap-2">
            <button onClick={onClose} className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700">
              Cancel
            </button>
            <button
              onClick={save}
              disabled={saving}
              className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
            >
              {saving && <Loader2 size={12} className="animate-spin" />}
              {isEdit ? "Save Changes" : "Create Adapter"}
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}

// ─────────────────────────────── Runtime health tab

function HealthTab({
  items,
  reconnecting,
  onReconnect,
}: {
  items: AdapterInstanceStatus[];
  reconnecting: string | null;
  onReconnect: (id: string) => void;
}) {
  const totals = useMemo(() => {
    const ok = items.reduce((s, a) => s + a.successfulReadCount, 0);
    const fail = items.reduce((s, a) => s + a.failedReadCount, 0);
    const healthy = items.filter((a) => a.health === "Healthy").length;
    return { ok, fail, healthy, count: items.length };
  }, [items]);

  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
        <StatTile label="Devices" value={String(totals.count)} icon={Plug} />
        <StatTile label="Healthy" value={`${totals.healthy}/${totals.count}`} icon={Activity} accent="text-green-400" />
        <StatTile label="Total Reads OK" value={totals.ok.toLocaleString()} icon={RefreshCw} />
        <StatTile
          label="Failed Reads"
          value={totals.fail.toLocaleString()}
          icon={RefreshCw}
          accent={totals.fail > 0 ? "text-amber-400" : "text-gray-300"}
        />
      </div>

      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="px-4 py-3 border-b border-gray-800">
          <h3 className="text-sm font-semibold text-white">Live Adapter Diagnostics</h3>
          <p className="text-xs text-gray-500 mt-0.5">Real-time metrics across every device instance (refreshes every 5s).</p>
        </div>
        {items.length === 0 ? (
          <div className="px-4 py-8 text-center text-gray-500 text-sm">No adapters configured.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-gray-950 text-gray-400 text-left">
                <tr>
                  <th className="px-4 py-2 font-medium">Instance</th>
                  <th className="px-4 py-2 font-medium">Type</th>
                  <th className="px-4 py-2 font-medium">Endpoint</th>
                  <th className="px-4 py-2 font-medium">State</th>
                  <th className="px-4 py-2 font-medium text-right">Reads OK</th>
                  <th className="px-4 py-2 font-medium text-right">Failed</th>
                  <th className="px-4 py-2 font-medium text-right">Tags</th>
                  <th className="px-4 py-2 font-medium text-right">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {items.map((a) => (
                  <tr key={a.instance.id} className="hover:bg-gray-800/40">
                    <td className="px-4 py-2 text-white font-mono text-xs">{a.instance.id}</td>
                    <td className="px-4 py-2 text-gray-400">{a.instance.protocol}</td>
                    <td className="px-4 py-2 text-gray-500 font-mono text-xs">
                      {a.instance.host}:{a.instance.port}
                    </td>
                    <td className="px-4 py-2">
                      <HealthBadge health={a.health} />
                    </td>
                    <td className="px-4 py-2 text-right text-gray-300 tabular-nums">
                      {a.successfulReadCount.toLocaleString()}
                    </td>
                    <td className="px-4 py-2 text-right tabular-nums">
                      <span className={a.failedReadCount > 0 ? "text-amber-400" : "text-gray-500"}>
                        {a.failedReadCount.toLocaleString()}
                      </span>
                    </td>
                    <td className="px-4 py-2 text-right text-gray-400 tabular-nums">{a.subscribedTags}</td>
                    <td className="px-4 py-2 text-right">
                      <button
                        onClick={() => onReconnect(a.instance.id)}
                        disabled={reconnecting === a.instance.id}
                        className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded text-xs bg-gray-800 text-gray-200 hover:bg-industrial-600/30 hover:text-industrial-200 border border-gray-700 disabled:opacity-50"
                      >
                        {reconnecting === a.instance.id ? (
                          <Loader2 size={12} className="animate-spin" />
                        ) : (
                          <RefreshCw size={12} />
                        )}
                        Reconnect
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}

function StatTile({
  label,
  value,
  icon: Icon,
  accent = "text-gray-100",
}: {
  label: string;
  value: string;
  icon: typeof Plug;
  accent?: string;
}) {
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-3 flex items-center gap-3">
      <div className="p-2 rounded bg-gray-800 text-gray-400">
        <Icon size={16} />
      </div>
      <div>
        <div className="text-[10px] uppercase tracking-wider text-gray-500">{label}</div>
        <div className={`text-lg font-semibold tabular-nums ${accent}`}>{value}</div>
      </div>
    </div>
  );
}

// ─────────────────────────────── primitives

const inputCls =
  "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600";

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <div className="mt-1">{children}</div>
    </label>
  );
}
