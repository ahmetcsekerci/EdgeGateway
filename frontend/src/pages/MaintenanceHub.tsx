import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  Wrench,
  Plus,
  LayoutGrid,
  List,
  X,
  Loader2,
  Trash2,
  Bell,
  User,
  Calendar,
  RefreshCw,
} from "lucide-react";
import {
  getWorkOrders,
  getAssignees,
  createWorkOrder,
  dueDateToIso,
  updateWorkOrder,
  deleteWorkOrder,
  getWorkOrderHistory,
  getApprovalSettings,
  approveWorkOrder,
  rejectWorkOrder,
  WORK_ORDER_STATUSES,
  WORK_ORDER_PRIORITIES,
  type WorkOrder,
  type WorkOrderStatus,
  type WorkOrderPriority,
  type Assignee,
  type WorkOrderHistory,
  type ApprovalSettings,
  type WorkOrderChangeEvent,
} from "@/api/workorders";
import { useAuth } from "@/auth/AuthContext";
import { useToast } from "@/toast/ToastContext";
import { useWorkOrderStream } from "@/telemetry/useTelemetry";
import { Check, XCircle, History, ShieldAlert } from "lucide-react";

// ─────────────────────────────────────────── styling helpers

const STATUS_LABEL: Record<WorkOrderStatus, string> = {
  Open: "Open",
  InProgress: "In Progress",
  PendingApproval: "Pending Approval",
  Resolved: "Resolved",
  Closed: "Closed",
};

const STATUS_ACCENT: Record<WorkOrderStatus, string> = {
  Open: "border-t-slate-500",
  InProgress: "border-t-blue-500",
  PendingApproval: "border-t-amber-500",
  Resolved: "border-t-emerald-500",
  Closed: "border-t-gray-600",
};

const PRIORITY_BADGE: Record<WorkOrderPriority, string> = {
  Critical: "bg-red-500/15 text-red-400 border-red-500/30",
  High: "bg-orange-500/15 text-orange-400 border-orange-500/30",
  Medium: "bg-amber-500/15 text-amber-400 border-amber-500/30",
  Low: "bg-slate-500/15 text-slate-400 border-slate-500/30",
};

function fmtDate(iso: string | null): string {
  if (!iso) return "—";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "—" : d.toLocaleDateString();
}

// ─────────────────────────────────────────── main

export default function MaintenanceHub() {
  const { hasRole, user } = useAuth();
  const { addToast } = useToast();
  const canDelete = hasRole("supervisor");

  const [approval, setApproval] = useState<ApprovalSettings | null>(null);
  const canApprove =
    !!approval?.enabled &&
    !!user &&
    (approval.structure === "ManagerBased"
      ? user.role === "admin"
      : approval.approvalRoles.includes(user.role));

  const [orders, setOrders] = useState<WorkOrder[]>([]);
  const [assignees, setAssignees] = useState<Assignee[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [view, setView] = useState<"kanban" | "table">("kanban");
  const [filterPriority, setFilterPriority] = useState("all");

  const [createOpen, setCreateOpen] = useState(false);
  const [detail, setDetail] = useState<WorkOrder | null>(null);
  // Pending drag → approval prompt (set by the drop interceptor).
  const [approvalPrompt, setApprovalPrompt] = useState<{
    order: WorkOrder;
    target: WorkOrderStatus;
  } | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const list = await getWorkOrders(
        filterPriority !== "all" ? { priority: filterPriority } : undefined,
      );
      setOrders(list);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Failed to load work orders");
    } finally {
      setLoading(false);
    }
  }, [filterPriority]);

  useEffect(() => {
    load();
  }, [load]);

  useEffect(() => {
    getAssignees()
      .then(setAssignees)
      .catch(() => setAssignees([]));
    getApprovalSettings()
      .then(setApproval)
      .catch(() => setApproval(null));
  }, []);

  // Reconcile one order into state from an authoritative server record.
  const patchOrder = useCallback((wo: WorkOrder) => {
    setOrders((prev) =>
      prev.some((o) => o.id === wo.id)
        ? prev.map((o) => (o.id === wo.id ? wo : o))
        : [wo, ...prev],
    );
  }, []);

  // Real-time cross-session sync (SignalR "WorkOrderChanged"). No toast here —
  // toasts fire only for the acting user's own interactions.
  useWorkOrderStream((evt: WorkOrderChangeEvent) => {
    setOrders((prev) => {
      if (evt.action === "deleted") return prev.filter((o) => o.id !== evt.id);
      const idx = prev.findIndex((o) => o.id === evt.id);
      if (idx === -1) {
        void load(); // unknown id (created elsewhere) → refetch full record
        return prev;
      }
      const next = [...prev];
      next[idx] = {
        ...next[idx],
        status: evt.status,
        priority: evt.priority,
        assignedToUserId: evt.assignedToUserId,
      };
      return next;
    });
  });

  // Transition RBAC — mirrors backend enforcement. null = allowed.
  const denyReason = (target: WorkOrderStatus): string | null => {
    if (!hasRole("operator")) return "Your role cannot modify work orders.";
    if (target === "Closed" && !hasRole("supervisor"))
      return "Access Denied: Your role cannot transition tickets to Closed.";
    return null;
  };

  // Commit a stage change and reconcile the card to the backend's effective
  // status (e.g. PendingApproval) — never leaves a stale/optimistic column.
  const commitMove = useCallback(
    async (id: string, target: WorkOrderStatus, notes?: string) => {
      const title = orders.find((o) => o.id === id)?.title ?? "Work order";
      try {
        const updated = await updateWorkOrder(
          id,
          notes != null ? { status: target, resolutionNotes: notes } : { status: target },
        );
        patchOrder(updated);
        if (updated.status === "PendingApproval") {
          addToast(
            "info",
            "Submitted for approval",
            `'${updated.title}' is awaiting approval.`,
          );
        } else {
          addToast(
            "success",
            "Status updated",
            `'${updated.title}' → ${STATUS_LABEL[updated.status]}`,
          );
        }
      } catch (e) {
        addToast(
          "error",
          "Update failed",
          e instanceof Error ? e.message : `Could not update '${title}'.`,
        );
        await load(); // resync to server truth
      }
    },
    [orders, patchOrder, addToast, load],
  );

  // Drag-drop interceptor — runs BEFORE any UI state change or backend call.
  const requestMove = (id: string, target: WorkOrderStatus) => {
    const order = orders.find((o) => o.id === id);
    if (!order || order.status === target) return;

    // PendingApproval is a system-managed state — not a manual drop target.
    if (target === "PendingApproval") {
      addToast(
        "warning",
        "Not allowed",
        "Pending Approval is set by the approval workflow, not manually.",
      );
      return;
    }

    // 1) Unauthorized move → block immediately, card stays put.
    const reason = denyReason(target);
    if (reason) {
      addToast("error", "Access Denied", reason);
      return;
    }

    // 2) Approval required → open the notes modal, card stays put.
    if (approval?.enabled && (target === "Resolved" || target === "Closed")) {
      setApprovalPrompt({ order, target });
      return;
    }

    // 3) Normal transition.
    void commitMove(id, target);
  };

  return (
    <div className="space-y-4">
      {/* Header */}
      <div className="flex items-center justify-between flex-wrap gap-3">
        <div className="flex items-center gap-2">
          <Wrench size={20} className="text-industrial-500" />
          <h2 className="text-xl font-semibold text-white">Maintenance Hub</h2>
          <span className="text-xs text-gray-500">({orders.length})</span>
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <select
            value={filterPriority}
            onChange={(e) => setFilterPriority(e.target.value)}
            className="px-2 py-1.5 rounded bg-gray-900 border border-gray-700 text-xs text-gray-300"
          >
            <option value="all">All Priorities</option>
            {WORK_ORDER_PRIORITIES.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>

          {/* View toggle */}
          <div className="flex rounded-md overflow-hidden border border-gray-700">
            <button
              onClick={() => setView("kanban")}
              className={`flex items-center gap-1.5 px-2.5 py-1.5 text-xs ${
                view === "kanban"
                  ? "bg-industrial-600 text-white"
                  : "bg-gray-900 text-gray-400 hover:text-gray-200"
              }`}
            >
              <LayoutGrid size={13} /> Kanban
            </button>
            <button
              onClick={() => setView("table")}
              className={`flex items-center gap-1.5 px-2.5 py-1.5 text-xs ${
                view === "table"
                  ? "bg-industrial-600 text-white"
                  : "bg-gray-900 text-gray-400 hover:text-gray-200"
              }`}
            >
              <List size={13} /> Table
            </button>
          </div>

          <button
            onClick={load}
            title="Refresh"
            className="p-1.5 rounded bg-gray-800 text-gray-300 hover:bg-gray-700 border border-gray-700"
          >
            <RefreshCw size={13} />
          </button>

          <button
            onClick={() => setCreateOpen(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
          >
            <Plus size={14} /> New Work Order
          </button>
        </div>
      </div>

      {error && (
        <div className="px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-sm">
          {error}
        </div>
      )}

      {loading ? (
        <div className="px-4 py-16 text-center text-gray-500 flex items-center justify-center gap-2">
          <Loader2 size={16} className="animate-spin" /> Loading…
        </div>
      ) : view === "kanban" ? (
        <KanbanBoard orders={orders} onMove={requestMove} onOpen={setDetail} />
      ) : (
        <TableView orders={orders} onOpen={setDetail} />
      )}

      {createOpen && (
        <CreateModal
          assignees={assignees}
          onClose={() => setCreateOpen(false)}
          onCreated={(wo) => {
            setCreateOpen(false);
            patchOrder(wo);
            addToast("success", "Work order created", `'${wo.title}' was created.`);
          }}
        />
      )}

      {detail && (
        <DetailModal
          order={detail}
          assignees={assignees}
          canDelete={canDelete}
          canApprove={canApprove}
          approvalEnabled={!!approval?.enabled}
          onClose={() => setDetail(null)}
          onSaved={(wo) => {
            setDetail(null);
            if (wo) patchOrder(wo);
          }}
          onDeleted={(id) => {
            setDetail(null);
            setOrders((prev) => prev.filter((o) => o.id !== id));
          }}
        />
      )}

      {approvalPrompt && (
        <ApprovalPromptModal
          order={approvalPrompt.order}
          target={approvalPrompt.target}
          onClose={() => setApprovalPrompt(null)}
          onSubmit={async (notes) => {
            const { order, target } = approvalPrompt;
            setApprovalPrompt(null);
            await commitMove(order.id, target, notes);
          }}
        />
      )}
    </div>
  );
}

// ─────────────────────────────────────────── Kanban

function KanbanBoard({
  orders,
  onMove,
  onOpen,
}: {
  orders: WorkOrder[];
  onMove: (id: string, status: WorkOrderStatus) => void;
  onOpen: (o: WorkOrder) => void;
}) {
  const [dragId, setDragId] = useState<string | null>(null);
  const [overCol, setOverCol] = useState<WorkOrderStatus | null>(null);

  const grouped = useMemo(() => {
    const g: Record<WorkOrderStatus, WorkOrder[]> = {
      Open: [],
      InProgress: [],
      PendingApproval: [],
      Resolved: [],
      Closed: [],
    };
    for (const o of orders) g[o.status]?.push(o);
    return g;
  }, [orders]);

  return (
    <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 xl:grid-cols-5 gap-3">
      {WORK_ORDER_STATUSES.map((status) => (
        <div
          key={status}
          onDragOver={(e) => {
            e.preventDefault();
            setOverCol(status);
          }}
          onDragLeave={() => setOverCol((c) => (c === status ? null : c))}
          onDrop={(e) => {
            e.preventDefault();
            const id = e.dataTransfer.getData("text/plain");
            setOverCol(null);
            setDragId(null);
            if (id) onMove(id, status);
          }}
          className={`bg-gray-900 border rounded-lg flex flex-col min-h-[24rem] border-t-2 ${STATUS_ACCENT[status]} ${
            overCol === status ? "border-industrial-500" : "border-gray-800"
          }`}
        >
          <div className="px-3 py-2 border-b border-gray-800 flex items-center justify-between">
            <span className="text-xs font-semibold text-gray-200 uppercase tracking-wider">
              {STATUS_LABEL[status]}
            </span>
            <span className="text-xs text-gray-600">{grouped[status].length}</span>
          </div>
          <div className="flex-1 p-2 space-y-2 overflow-y-auto">
            {grouped[status].map((o) => (
              <div
                key={o.id}
                draggable
                onDragStart={(e) => {
                  e.dataTransfer.setData("text/plain", o.id);
                  e.dataTransfer.effectAllowed = "move";
                  setDragId(o.id);
                }}
                onDragEnd={() => setDragId(null)}
                onClick={() => onOpen(o)}
                className={`rounded-md bg-gray-950 border border-gray-800 p-2.5 cursor-grab hover:border-gray-600 active:cursor-grabbing ${
                  dragId === o.id ? "opacity-50" : ""
                }`}
              >
                <div className="flex items-start justify-between gap-2">
                  <span className="text-xs font-medium text-gray-100 leading-snug">
                    {o.title}
                  </span>
                  <span
                    className={`shrink-0 px-1.5 py-0.5 rounded-full text-[10px] font-medium border ${PRIORITY_BADGE[o.priority]}`}
                  >
                    {o.priority}
                  </span>
                </div>
                <div className="mt-2 flex items-center gap-3 text-[10px] text-gray-500">
                  {o.triggeredByAlarmId && (
                    <span
                      className="flex items-center gap-0.5 text-amber-400"
                      title={`Alarm #${o.triggeredByAlarmId}`}
                    >
                      <Bell size={10} /> alarm
                    </span>
                  )}
                  {o.assignedToUserId && (
                    <span className="flex items-center gap-0.5 truncate">
                      <User size={10} /> {o.assignedToUserId}
                    </span>
                  )}
                </div>
              </div>
            ))}
            {grouped[status].length === 0 && (
              <div className="text-center text-[11px] text-gray-700 py-8">
                Drop tickets here
              </div>
            )}
          </div>
        </div>
      ))}
    </div>
  );
}

// ─────────────────────────────────────────── Table

function TableView({
  orders,
  onOpen,
}: {
  orders: WorkOrder[];
  onOpen: (o: WorkOrder) => void;
}) {
  if (orders.length === 0) {
    return (
      <div className="bg-gray-900 border border-gray-800 rounded-lg px-4 py-16 text-center text-gray-500 text-sm">
        No work orders. Create one or wait for an alarm trigger.
      </div>
    );
  }
  return (
    <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="bg-gray-950 text-gray-400 text-left text-xs">
            <tr>
              <th className="px-4 py-2 font-medium">Title</th>
              <th className="px-4 py-2 font-medium">Priority</th>
              <th className="px-4 py-2 font-medium">Status</th>
              <th className="px-4 py-2 font-medium">Assigned</th>
              <th className="px-4 py-2 font-medium">Source</th>
              <th className="px-4 py-2 font-medium">Due</th>
              <th className="px-4 py-2 font-medium">Created</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-gray-800">
            {orders.map((o) => (
              <tr
                key={o.id}
                onClick={() => onOpen(o)}
                className="hover:bg-gray-800/40 cursor-pointer"
              >
                <td className="px-4 py-2 text-gray-100">{o.title}</td>
                <td className="px-4 py-2">
                  <span
                    className={`px-2 py-0.5 rounded-full text-xs border ${PRIORITY_BADGE[o.priority]}`}
                  >
                    {o.priority}
                  </span>
                </td>
                <td className="px-4 py-2 text-gray-300">
                  {STATUS_LABEL[o.status]}
                </td>
                <td className="px-4 py-2 text-gray-400">
                  {o.assignedToUserId || "—"}
                </td>
                <td className="px-4 py-2">
                  {o.triggeredByAlarmId ? (
                    <span className="text-amber-400 text-xs flex items-center gap-1">
                      <Bell size={11} /> Alarm #{o.triggeredByAlarmId}
                    </span>
                  ) : (
                    <span className="text-gray-600 text-xs">Manual</span>
                  )}
                </td>
                <td className="px-4 py-2 text-gray-500 text-xs">
                  {fmtDate(o.dueDate)}
                </td>
                <td className="px-4 py-2 text-gray-500 text-xs">
                  {fmtDate(o.createdAt)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── Create modal

function CreateModal({
  assignees,
  onClose,
  onCreated,
}: {
  assignees: Assignee[];
  onClose: () => void;
  onCreated: (wo: WorkOrder) => void;
}) {
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [priority, setPriority] = useState<WorkOrderPriority>("Medium");
  const [assignedTo, setAssignedTo] = useState("");
  const [dueDate, setDueDate] = useState("");
  const dueDateInput = useRef<HTMLInputElement>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      const created = await createWorkOrder({
        title: title.trim(),
        description: description.trim(),
        priority,
        assignedToUserId: assignedTo || null,
        dueDate: dueDateToIso(dueDateInput.current?.value ?? dueDate),
      });
      onCreated(created);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Create failed");
    } finally {
      setSaving(false);
    }
  };

  return (
    <ModalShell title="New Work Order" onClose={onClose}>
      {error && <ErrorBox>{error}</ErrorBox>}
      <Field label="Title">
        <input
          className={inputCls}
          value={title}
          onChange={(e) => setTitle(e.target.value)}
          autoFocus
        />
      </Field>
      <Field label="Description">
        <textarea
          className={`${inputCls} h-20 resize-none`}
          value={description}
          onChange={(e) => setDescription(e.target.value)}
        />
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Priority">
          <select
            className={inputCls}
            value={priority}
            onChange={(e) => setPriority(e.target.value as WorkOrderPriority)}
          >
            {WORK_ORDER_PRIORITIES.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Due Date">
          <input
            ref={dueDateInput}
            type="date"
            className={inputCls}
            value={dueDate}
            onChange={(e) => setDueDate(e.target.value)}
          />
        </Field>
      </div>
      <Field label="Assign Technician">
        <select
          className={inputCls}
          value={assignedTo}
          onChange={(e) => setAssignedTo(e.target.value)}
        >
          <option value="">— Unassigned —</option>
          {assignees.map((a) => (
            <option key={a.username} value={a.username}>
              {a.fullName ? `${a.fullName} (${a.username})` : a.username}
            </option>
          ))}
        </select>
      </Field>
      <ModalActions
        onClose={onClose}
        onSave={save}
        saving={saving}
        disabled={!title.trim()}
      />
    </ModalShell>
  );
}

// ─────────────────────────────────────────── Detail / resolution modal

function DetailModal({
  order,
  assignees,
  canDelete,
  canApprove,
  approvalEnabled,
  onClose,
  onSaved,
  onDeleted,
}: {
  order: WorkOrder;
  assignees: Assignee[];
  canDelete: boolean;
  canApprove: boolean;
  approvalEnabled: boolean;
  onClose: () => void;
  onSaved: (wo: WorkOrder | null) => void;
  onDeleted: (id: string) => void;
}) {
  const { addToast } = useToast();
  const [status, setStatus] = useState<WorkOrderStatus>(order.status);
  const [priority, setPriority] = useState<WorkOrderPriority>(order.priority);
  const [assignedTo, setAssignedTo] = useState(order.assignedToUserId ?? "");
  const [notes, setNotes] = useState(order.resolutionNotes ?? "");
  const [saving, setSaving] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [history, setHistory] = useState<WorkOrderHistory[]>([]);

  const pending = order.status === "PendingApproval";

  useEffect(() => {
    getWorkOrderHistory(order.id)
      .then(setHistory)
      .catch(() => setHistory([]));
  }, [order.id]);

  const save = async () => {
    setSaving(true);
    setError(null);
    const assigneeChanged = (order.assignedToUserId ?? "") !== (assignedTo || "");
    const statusChanged = order.status !== status;
    try {
      const updated = await updateWorkOrder(order.id, {
        status,
        priority,
        assignedToUserId: assignedTo || null,
        resolutionNotes: notes,
      });
      // Prefer the most meaningful toast for this save.
      if (updated.status === "PendingApproval" && statusChanged) {
        addToast("info", "Submitted for approval", `'${updated.title}' is awaiting approval.`);
      } else if (statusChanged) {
        addToast("success", "Status updated", `'${updated.title}' → ${STATUS_LABEL[updated.status]}`);
      } else if (assigneeChanged) {
        addToast(
          "success",
          "Technician assigned",
          assignedTo ? `'${updated.title}' assigned to ${assignedTo}.` : `'${updated.title}' unassigned.`,
        );
      } else {
        addToast("success", "Work order updated", `'${updated.title}' saved.`);
      }
      onSaved(updated);
    } catch (e) {
      const msg = e instanceof Error ? e.message : "Update failed";
      setError(msg);
      addToast("error", "Update failed", msg);
    } finally {
      setSaving(false);
    }
  };

  const decide = async (approve: boolean) => {
    setSaving(true);
    setError(null);
    try {
      const updated = approve
        ? await approveWorkOrder(order.id, notes)
        : await rejectWorkOrder(order.id, notes);
      addToast(
        approve ? "success" : "warning",
        approve ? "Work order approved" : "Work order rejected",
        `'${order.title}' → ${STATUS_LABEL[updated.status]}`,
      );
      onSaved(updated);
    } catch (e) {
      const msg = e instanceof Error ? e.message : "Action failed";
      setError(msg);
      addToast("error", "Action failed", msg);
    } finally {
      setSaving(false);
    }
  };

  const remove = async () => {
    setDeleting(true);
    try {
      await deleteWorkOrder(order.id);
      addToast("success", "Work order deleted", `'${order.title}' was removed.`);
      onDeleted(order.id);
    } catch (e) {
      const msg = e instanceof Error ? e.message : "Delete failed";
      setError(msg);
      addToast("error", "Delete failed", msg);
      setDeleting(false);
    }
  };

  return (
    <ModalShell title={order.title} onClose={onClose}>
      {error && <ErrorBox>{error}</ErrorBox>}

      {order.description && (
        <p className="text-xs text-gray-400 whitespace-pre-wrap">
          {order.description}
        </p>
      )}

      {order.triggeredByAlarmId && (
        <div className="flex items-center gap-2 px-3 py-2 rounded bg-amber-900/20 border border-amber-800/50 text-amber-300 text-xs">
          <Bell size={13} />
          Auto-generated from alarm event #{order.triggeredByAlarmId}
        </div>
      )}

      {/* Pending-approval banner + approve/reject (approvers only) */}
      {pending && (
        <div className="px-3 py-2.5 rounded bg-amber-900/20 border border-amber-800/50 space-y-2">
          <div className="text-xs text-amber-300 font-medium">
            Awaiting approval to close this work order.
          </div>
          {canApprove ? (
            <div className="flex gap-2">
              <button
                onClick={() => decide(true)}
                disabled={saving}
                className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-emerald-600 text-white hover:bg-emerald-500 disabled:opacity-50"
              >
                <Check size={13} /> Approve
              </button>
              <button
                onClick={() => decide(false)}
                disabled={saving}
                className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600 disabled:opacity-50"
              >
                <XCircle size={13} /> Reject
              </button>
            </div>
          ) : (
            <div className="text-[11px] text-gray-500">
              Only authorized approvers can approve or reject.
            </div>
          )}
        </div>
      )}

      {approvalEnabled && !pending && (
        <p className="text-[11px] text-gray-500">
          Approval workflow is on — moving to Resolved/Closed requests approval.
        </p>
      )}

      <div className="grid grid-cols-2 gap-3">
        <Field label="Status">
          <select
            className={inputCls}
            value={status}
            onChange={(e) => setStatus(e.target.value as WorkOrderStatus)}
          >
            {WORK_ORDER_STATUSES.map((s) => (
              <option key={s} value={s}>
                {STATUS_LABEL[s]}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Priority">
          <select
            className={inputCls}
            value={priority}
            onChange={(e) => setPriority(e.target.value as WorkOrderPriority)}
          >
            {WORK_ORDER_PRIORITIES.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
        </Field>
      </div>

      <Field label="Assigned Technician">
        <select
          className={inputCls}
          value={assignedTo}
          onChange={(e) => setAssignedTo(e.target.value)}
        >
          <option value="">— Unassigned —</option>
          {assignees.map((a) => (
            <option key={a.username} value={a.username}>
              {a.fullName ? `${a.fullName} (${a.username})` : a.username}
            </option>
          ))}
        </select>
      </Field>

      <Field label="Resolution / Repair Notes">
        <textarea
          className={`${inputCls} h-24 resize-none`}
          value={notes}
          onChange={(e) => setNotes(e.target.value)}
          placeholder="Describe the fix applied…"
        />
      </Field>

      {/* Chronological timeline / activity stream */}
      <Timeline history={history} />

      <div className="flex items-center justify-between gap-2 pt-1 text-xs text-gray-600">
        <span className="flex items-center gap-1">
          <Calendar size={11} /> Due {fmtDate(order.dueDate)}
        </span>
        <span>Created {fmtDate(order.createdAt)}</span>
      </div>

      <div className="flex items-center justify-between gap-2 pt-1">
        {canDelete ? (
          <button
            onClick={remove}
            disabled={deleting}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs text-red-400 hover:bg-red-900/30 border border-red-900/50 disabled:opacity-50"
          >
            {deleting ? (
              <Loader2 size={12} className="animate-spin" />
            ) : (
              <Trash2 size={12} />
            )}
            Delete
          </button>
        ) : (
          <span />
        )}
        <div className="flex gap-2">
          <button
            onClick={onClose}
            className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
          >
            Cancel
          </button>
          <button
            onClick={save}
            disabled={saving}
            className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
          >
            {saving && <Loader2 size={12} className="animate-spin" />}
            Save
          </button>
        </div>
      </div>
    </ModalShell>
  );
}

// ─────────────────────────────────────────── approval prompt (drag interceptor)

function ApprovalPromptModal({
  order,
  target,
  onClose,
  onSubmit,
}: {
  order: WorkOrder;
  target: WorkOrderStatus;
  onClose: () => void;
  onSubmit: (notes: string) => void | Promise<void>;
}) {
  const [notes, setNotes] = useState(order.resolutionNotes ?? "");
  const [submitting, setSubmitting] = useState(false);

  const submit = async () => {
    setSubmitting(true);
    await onSubmit(notes.trim());
    // Parent closes the modal on success; if it stays mounted, re-enable.
    setSubmitting(false);
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-amber-800/60 rounded-lg w-full max-w-md">
        <div className="flex items-center gap-2 px-4 py-3 border-b border-gray-800">
          <ShieldAlert size={16} className="text-amber-400" />
          <h3 className="text-sm font-semibold text-white">Approval Required</h3>
        </div>
        <div className="p-4 space-y-3">
          <p className="text-xs text-gray-400">
            Moving{" "}
            <span className="text-gray-200 font-medium">“{order.title}”</span> to{" "}
            <span className="text-amber-300 font-medium">{STATUS_LABEL[target]}</span>{" "}
            requires approval. Enter handoff/completion notes to submit for
            approval.
          </p>
          <Field label="Handoff / Completion Notes">
            <textarea
              className={`${inputCls} h-24 resize-none`}
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
              placeholder="Describe the work completed for the approver…"
              autoFocus
            />
          </Field>
          <div className="flex justify-end gap-2 pt-1">
            <button
              onClick={onClose}
              disabled={submitting}
              className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700 disabled:opacity-50"
            >
              Cancel
            </button>
            <button
              onClick={submit}
              disabled={submitting}
              className="px-4 py-1.5 rounded text-xs bg-amber-600 text-white hover:bg-amber-500 disabled:opacity-50 flex items-center gap-1.5"
            >
              {submitting && <Loader2 size={12} className="animate-spin" />}
              Submit for Approval
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}

// ─────────────────────────────────────────── shared bits

const inputCls =
  "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600";

function ModalShell({
  title,
  onClose,
  children,
}: {
  title: string;
  onClose: () => void;
  children: React.ReactNode;
}) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-lg max-h-[90vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800 sticky top-0 bg-gray-900">
          <h3 className="text-sm font-semibold text-white truncate pr-4">
            {title}
          </h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white shrink-0">
            <X size={16} />
          </button>
        </div>
        <div className="p-4 space-y-3">{children}</div>
      </div>
    </div>
  );
}

function ModalActions({
  onClose,
  onSave,
  saving,
  disabled,
}: {
  onClose: () => void;
  onSave: () => void;
  saving: boolean;
  disabled?: boolean;
}) {
  return (
    <div className="flex justify-end gap-2 pt-1">
      <button
        onClick={onClose}
        className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
      >
        Cancel
      </button>
      <button
        onClick={onSave}
        disabled={saving || disabled}
        className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
      >
        {saving && <Loader2 size={12} className="animate-spin" />}
        Create
      </button>
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <div className="mt-1">{children}</div>
    </label>
  );
}

function ErrorBox({ children }: { children: React.ReactNode }) {
  return (
    <div className="px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-xs">
      {children}
    </div>
  );
}

// ─────────────────────────────────────────── timeline

const ACTION_DOT: Record<string, string> = {
  CREATED: "bg-slate-400",
  ASSIGNED: "bg-sky-400",
  STATUS_CHANGE: "bg-blue-400",
  STATUS_CHANGE_REQUESTED: "bg-amber-400",
  APPROVED: "bg-emerald-400",
  REJECTED: "bg-red-400",
};

function describeAction(h: WorkOrderHistory): string {
  switch (h.action) {
    case "CREATED":
      return "created this work order";
    case "ASSIGNED":
      return h.comments ?? "changed assignment";
    case "STATUS_CHANGE":
      return `changed status ${h.fromStatus} → ${h.toStatus}`;
    case "STATUS_CHANGE_REQUESTED":
      return `requested approval to ${h.toStatus}`;
    case "APPROVED":
      return `approved (→ ${h.toStatus})`;
    case "REJECTED":
      return `rejected — returned to ${h.toStatus}`;
    default:
      return h.action;
  }
}

function Timeline({ history }: { history: WorkOrderHistory[] }) {
  return (
    <div>
      <div className="flex items-center gap-1.5 text-[10px] uppercase tracking-wider text-gray-500 mb-2">
        <History size={12} /> Activity Timeline
      </div>
      {history.length === 0 ? (
        <p className="text-[11px] text-gray-600">No activity recorded yet.</p>
      ) : (
        <ol className="relative border-l border-gray-800 ml-1.5 space-y-3">
          {history.map((h) => (
            <li key={h.id} className="ml-4">
              <span
                className={`absolute -left-[5px] mt-1 w-2 h-2 rounded-full ${
                  ACTION_DOT[h.action] ?? "bg-slate-500"
                }`}
              />
              <div className="text-xs text-gray-200">
                <span className="font-medium">{h.actorName}</span>{" "}
                <span className="text-gray-400">{describeAction(h)}</span>
              </div>
              {h.comments && h.action !== "ASSIGNED" && (
                <div className="text-[11px] text-gray-500 italic mt-0.5">
                  “{h.comments}”
                </div>
              )}
              <div className="text-[10px] text-gray-600 mt-0.5">
                {new Date(h.createdAt).toLocaleString()}
              </div>
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}
