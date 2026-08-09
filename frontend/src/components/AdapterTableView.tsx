// =====================================================
// EdgeGateway — Dense, sortable, searchable adapter/device table.
// Built for high-density installations (20+ devices).
// =====================================================

import { useMemo, useState } from "react";
import { Loader2, Plug, RefreshCw, Pencil, Trash2, ArrowUp, ArrowDown, Search } from "lucide-react";
import type { AdapterInstanceStatus, AdapterInstanceRecord } from "@/api/adapters";

const HEALTH_META: Record<string, { label: string; cls: string; dot: string }> = {
  Healthy: { label: "Healthy", cls: "text-green-400 border-green-800 bg-green-900/30", dot: "bg-green-400" },
  Degraded: { label: "Reconnecting", cls: "text-amber-400 border-amber-800 bg-amber-900/30", dot: "bg-amber-400" },
  Faulted: { label: "Faulted", cls: "text-red-400 border-red-800 bg-red-900/30", dot: "bg-red-400" },
  Stopped: { label: "Stopped", cls: "text-gray-400 border-gray-700 bg-gray-800/60", dot: "bg-gray-500" },
};

function Badge({ health }: { health: string }) {
  const m = HEALTH_META[health] ?? HEALTH_META.Stopped;
  return (
    <span className={`inline-flex items-center gap-1.5 px-2 py-0.5 rounded-full text-xs font-medium border ${m.cls}`}>
      <span className={`w-1.5 h-1.5 rounded-full ${m.dot}`} />
      {m.label}
    </span>
  );
}

type SortKey = "name" | "protocol" | "host" | "tags" | "ok";

export default function AdapterTableView({
  items,
  testing,
  reconnecting,
  onTest,
  onReconnect,
  onEdit,
  onDelete,
}: {
  items: AdapterInstanceStatus[];
  testing: string | null;
  reconnecting: string | null;
  onTest: (r: AdapterInstanceRecord) => void;
  onReconnect: (id: string) => void;
  onEdit: (r: AdapterInstanceRecord) => void;
  onDelete: (r: AdapterInstanceRecord) => void;
}) {
  const [query, setQuery] = useState("");
  const [sort, setSort] = useState<{ key: SortKey; dir: "asc" | "desc" }>({ key: "name", dir: "asc" });

  const rows = useMemo(() => {
    const q = query.trim().toLowerCase();
    let list = items;
    if (q) {
      list = items.filter((it) => {
        const i = it.instance;
        return (
          i.id.toLowerCase().includes(q) ||
          (i.name ?? "").toLowerCase().includes(q) ||
          i.protocol.toLowerCase().includes(q) ||
          `${i.host}:${i.port}`.toLowerCase().includes(q)
        );
      });
    }
    const dir = sort.dir === "asc" ? 1 : -1;
    return [...list].sort((a, b) => {
      switch (sort.key) {
        case "protocol":
          return a.instance.protocol.localeCompare(b.instance.protocol) * dir;
        case "host":
          return `${a.instance.host}:${a.instance.port}`.localeCompare(`${b.instance.host}:${b.instance.port}`) * dir;
        case "tags":
          return (a.subscribedTags - b.subscribedTags) * dir;
        case "ok":
          return (a.successfulReadCount - b.successfulReadCount) * dir;
        default:
          return (a.instance.name || a.instance.id).localeCompare(b.instance.name || b.instance.id) * dir;
      }
    });
  }, [items, query, sort]);

  const toggleSort = (key: SortKey) =>
    setSort((s) => (s.key === key ? { key, dir: s.dir === "asc" ? "desc" : "asc" } : { key, dir: "asc" }));

  const SortHead = ({ k, label, right }: { k: SortKey; label: string; right?: boolean }) => (
    <th className={`px-3 py-2 font-medium ${right ? "text-right" : ""}`}>
      <button
        onClick={() => toggleSort(k)}
        className={`inline-flex items-center gap-1 hover:text-gray-200 ${right ? "flex-row-reverse" : ""}`}
      >
        {label}
        {sort.key === k &&
          (sort.dir === "asc" ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}
      </button>
    </th>
  );

  return (
    <div className="space-y-3">
      <div className="relative w-64">
        <Search size={14} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500" />
        <input
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="Search devices…"
          className="pl-8 pr-3 py-1.5 rounded bg-gray-900 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600 w-full"
        />
      </div>

      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-gray-950 text-gray-400 text-left">
              <tr>
                <th className="px-3 py-2 font-medium">Status</th>
                <SortHead k="name" label="Device / Adapter" />
                <SortHead k="protocol" label="Protocol" />
                <SortHead k="host" label="Endpoint" />
                <th className="px-3 py-2 font-medium text-right">Unit ID</th>
                <th className="px-3 py-2 font-medium text-right">Polling</th>
                <SortHead k="tags" label="Tags" right />
                <SortHead k="ok" label="Reads (OK/Fail)" right />
                <th className="px-3 py-2 font-medium text-right">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-800">
              {rows.length === 0 ? (
                <tr>
                  <td colSpan={9} className="px-4 py-8 text-center text-gray-500">
                    {query ? "No devices match your search." : "No adapters configured."}
                  </td>
                </tr>
              ) : (
                rows.map((it) => {
                  const r = it.instance;
                  const isModbus = r.protocol.toLowerCase().includes("modbus");
                  return (
                    <tr key={r.id} className="hover:bg-gray-800/40">
                      <td className="px-3 py-2">
                        <Badge health={it.health} />
                      </td>
                      <td className="px-3 py-2">
                        <div className="text-gray-100">{r.name || r.id}</div>
                        <div className="text-[11px] text-gray-500 font-mono">{r.id}</div>
                      </td>
                      <td className="px-3 py-2 text-gray-400">{r.protocol}</td>
                      <td className="px-3 py-2 text-gray-400 font-mono text-xs">
                        {r.host}:{r.port}
                      </td>
                      <td className="px-3 py-2 text-right text-gray-400 tabular-nums">
                        {isModbus ? r.slaveId : "—"}
                      </td>
                      <td className="px-3 py-2 text-right text-gray-400 tabular-nums">{r.pollingIntervalMs} ms</td>
                      <td className="px-3 py-2 text-right text-gray-300 tabular-nums">{it.subscribedTags}</td>
                      <td className="px-3 py-2 text-right tabular-nums">
                        <span className="text-gray-300">{it.successfulReadCount.toLocaleString()}</span>
                        <span className="text-gray-600"> / </span>
                        <span className={it.failedReadCount > 0 ? "text-amber-400" : "text-gray-500"}>
                          {it.failedReadCount.toLocaleString()}
                        </span>
                      </td>
                      <td className="px-3 py-2">
                        <div className="flex items-center justify-end gap-1">
                          <IconBtn title="Test connection" onClick={() => onTest(r)} busy={testing === r.id}>
                            <Plug size={13} />
                          </IconBtn>
                          <IconBtn title="Reconnect" onClick={() => onReconnect(r.id)} busy={reconnecting === r.id}>
                            <RefreshCw size={13} />
                          </IconBtn>
                          <IconBtn title="Edit" onClick={() => onEdit(r)}>
                            <Pencil size={13} />
                          </IconBtn>
                          <IconBtn title="Delete" danger onClick={() => onDelete(r)}>
                            <Trash2 size={13} />
                          </IconBtn>
                        </div>
                      </td>
                    </tr>
                  );
                })
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  );
}

function IconBtn({
  children,
  title,
  onClick,
  busy,
  danger,
}: {
  children: React.ReactNode;
  title: string;
  onClick: () => void;
  busy?: boolean;
  danger?: boolean;
}) {
  return (
    <button
      onClick={onClick}
      disabled={busy}
      title={title}
      className={`p-1.5 rounded border border-gray-700 bg-gray-800 disabled:opacity-40 ${
        danger ? "text-gray-400 hover:bg-red-900/40 hover:text-red-400" : "text-gray-200 hover:bg-gray-700"
      }`}
    >
      {busy ? <Loader2 size={13} className="animate-spin" /> : children}
    </button>
  );
}
