import { useCallback, useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import {
  AlertTriangle,
  CheckCircle2,
  ClipboardCheck,
  ExternalLink,
  History,
  RefreshCw,
  ShieldCheck,
  Wrench,
} from "lucide-react";
import { useAuth } from "@/auth/AuthContext";
import {
  CommissioningChecklistPhase,
  CommissioningGateStatus,
  cancelCommissioningProject,
  commissioningGateStatusName,
  commissioningPhaseIs,
  commissioningStateName,
  createCommissioningProject,
  getCommissioningEvents,
  getCommissioningReadiness,
  listCommissioningProjects,
  listCommissioningSites,
  refreshCommissioningState,
  updateCommissioningChecklist,
  type CommissioningChecklistItem,
  type CommissioningEvent,
  type CommissioningProject,
  type CommissioningReadinessReport,
  type SiteSummary,
} from "@/api/commissioning";
import { listMigrationProjects, migrationStateName, type MigrationProject } from "@/api/migrations";

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

function gatePassed(status: number | string): boolean {
  return Number(status) === CommissioningGateStatus.Passed || String(status).toLowerCase() === "passed";
}

function stateClass(state: number | string): string {
  const name = commissioningStateName(state).toLowerCase();
  if (name === "commissioned") return "border-emerald-700/60 bg-emerald-950/30 text-emerald-300";
  if (name === "ready for cutover") return "border-sky-700/60 bg-sky-950/30 text-sky-300";
  if (name === "cutover in progress") return "border-amber-700/60 bg-amber-950/30 text-amber-300";
  if (name === "cancelled") return "border-gray-700 bg-gray-900 text-gray-400";
  return "border-gray-700 bg-gray-900 text-gray-300";
}

export default function CommissioningPage() {
  const { user, hasRole } = useAuth();
  const [sites, setSites] = useState<SiteSummary[]>([]);
  const [migrations, setMigrations] = useState<MigrationProject[]>([]);
  const [projects, setProjects] = useState<CommissioningProject[]>([]);
  const [selectedId, setSelectedId] = useState("");
  const [readiness, setReadiness] = useState<CommissioningReadinessReport | null>(null);
  const [events, setEvents] = useState<CommissioningEvent[]>([]);
  const [showCreate, setShowCreate] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [cancelReason, setCancelReason] = useState("");
  const [form, setForm] = useState({
    name: "",
    siteId: "",
    migrationProjectId: "",
    responsibleEngineer: user?.fullName ?? "",
    changeTicket: "",
  });

  const selected = useMemo(
    () => projects.find((project) => project.id === selectedId) ?? null,
    [projects, selectedId],
  );

  const loadProjectEvidence = useCallback(async (id: string) => {
    const [report, history] = await Promise.all([
      getCommissioningReadiness(id),
      getCommissioningEvents(id),
    ]);
    setReadiness(report);
    setEvents(history);
  }, []);

  const load = useCallback(async (preferId?: string) => {
    try {
      setBusy(true);
      setError("");
      const [nextSites, nextMigrations, nextProjects] = await Promise.all([
        listCommissioningSites(),
        listMigrationProjects(),
        listCommissioningProjects(),
      ]);
      setSites(nextSites);
      setMigrations(nextMigrations);
      setProjects(nextProjects);
      const nextId = preferId && nextProjects.some((project) => project.id === preferId)
        ? preferId
        : selectedId && nextProjects.some((project) => project.id === selectedId)
          ? selectedId
          : nextProjects[0]?.id ?? "";
      setSelectedId(nextId);
      if (nextId) await loadProjectEvidence(nextId);
      else {
        setReadiness(null);
        setEvents([]);
      }
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }, [loadProjectEvidence, selectedId]);

  useEffect(() => { void load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!selectedId) return;
    void loadProjectEvidence(selectedId).catch((err) => setError(errorText(err)));
  }, [selectedId, loadProjectEvidence]);

  async function createProject() {
    try {
      setBusy(true);
      setError("");
      setNotice("");
      const created = await createCommissioningProject(form);
      setForm({ name: "", siteId: "", migrationProjectId: "", responsibleEngineer: user?.fullName ?? "", changeTicket: "" });
      setShowCreate(false);
      await load(created.id);
      setNotice("Commissioning project created. Readiness is derived from the current engineering state; complete blockers in their owning workspace.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function updateChecklist(item: CommissioningChecklistItem, completed: boolean) {
    if (!selected) return;
    try {
      setBusy(true);
      setError("");
      const updated = await updateCommissioningChecklist(selected.id, item.id, completed, item.note ?? undefined);
      setProjects((current) => current.map((project) => project.id === updated.id ? updated : project));
      await loadProjectEvidence(selected.id);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function refreshState() {
    if (!selected) return;
    try {
      setBusy(true);
      setError("");
      const updated = await refreshCommissioningState(selected.id);
      setProjects((current) => current.map((project) => project.id === updated.id ? updated : project));
      await loadProjectEvidence(selected.id);
      setNotice(`Commissioning state refreshed to ${commissioningStateName(updated.state)} from live readiness evidence.`);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function cancelProject() {
    if (!selected || cancelReason.trim().length < 5) return;
    try {
      setBusy(true);
      setError("");
      const updated = await cancelCommissioningProject(selected.id, cancelReason);
      setProjects((current) => current.map((project) => project.id === updated.id ? updated : project));
      await loadProjectEvidence(selected.id);
      setNotice("Commissioning project cancelled. No field/control action was executed.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const fatItems = selected?.checklist.filter((item) => commissioningPhaseIs(item.phase, CommissioningChecklistPhase.Fat, "Fat")) ?? [];
  const satItems = selected?.checklist.filter((item) => commissioningPhaseIs(item.phase, CommissioningChecklistPhase.Sat, "Sat")) ?? [];

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 xl:flex-row xl:items-end xl:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-cyan-400"><Wrench size={15} /> Field engineering workflow</div>
          <h1 className="text-2xl font-semibold text-white">Commissioning Projects</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">Bring existing engineering capabilities into one site-readiness view. Automatic gates come from the live configuration; FAT/SAT checks remain human-recorded evidence.</p>
        </div>
        <div className="flex gap-2">
          <button type="button" disabled={busy} onClick={() => void load()} className="flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800 disabled:opacity-50"><RefreshCw size={15} className={busy ? "animate-spin" : ""} /> Refresh</button>
          <button type="button" onClick={() => setShowCreate((value) => !value)} className="rounded bg-industrial-600 px-3 py-2 text-sm text-white">New project</button>
        </div>
      </header>

      <div className="rounded border border-amber-900/50 bg-amber-950/20 p-3 text-sm text-amber-200"><div className="flex items-start gap-2"><ShieldCheck size={17} className="mt-0.5 shrink-0" /><span>Commissioning readiness does not bypass engineering ownership. A blocked gate links back to the page where the underlying configuration must actually be fixed.</span></div></div>
      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-900/60 bg-emerald-950/20 px-4 py-3 text-sm text-emerald-300">{notice}</div>}

      {showCreate && <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <h2 className="mb-3 text-sm font-semibold text-white">Create site commissioning project</h2>
        <div className="grid gap-3 lg:grid-cols-2">
          <label className="text-xs text-gray-400">Project name<input className="input mt-1 w-full" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder="Plant A legacy SCADA modernization" /></label>
          <label className="text-xs text-gray-400">Change ticket<input className="input mt-1 w-full" value={form.changeTicket} onChange={(e) => setForm({ ...form, changeTicket: e.target.value })} placeholder="CHG-2026-0042" /></label>
          <label className="text-xs text-gray-400">Site<select className="input mt-1 w-full" value={form.siteId} onChange={(e) => setForm({ ...form, siteId: e.target.value })}><option value="">Select site…</option>{sites.map((site) => <option key={site.id} value={site.id}>{site.name} — {site.id}</option>)}</select></label>
          <label className="text-xs text-gray-400">Brownfield migration<select className="input mt-1 w-full" value={form.migrationProjectId} onChange={(e) => setForm({ ...form, migrationProjectId: e.target.value })}><option value="">Select migration project…</option>{migrations.map((migration) => <option key={migration.id} value={migration.id}>{migration.name} — {migrationStateName(migration.state)}</option>)}</select></label>
          <label className="text-xs text-gray-400 lg:col-span-2">Responsible engineer<input className="input mt-1 w-full" value={form.responsibleEngineer} onChange={(e) => setForm({ ...form, responsibleEngineer: e.target.value })} /></label>
        </div>
        <div className="mt-3 flex justify-end"><button type="button" disabled={busy || !form.name.trim() || !form.siteId || !form.migrationProjectId || !form.responsibleEngineer.trim() || !form.changeTicket.trim()} onClick={() => void createProject()} className="rounded bg-industrial-600 px-4 py-2 text-sm text-white disabled:opacity-40">Create commissioning project</button></div>
      </section>}

      <div className="grid gap-5 xl:grid-cols-[300px_minmax(0,1fr)]">
        <aside className="rounded-lg border border-gray-800 bg-gray-950/50 p-3">
          <div className="mb-3 flex items-center justify-between"><h2 className="text-sm font-semibold text-white">Projects</h2><span className="text-xs text-gray-500">{projects.length}</span></div>
          <div className="space-y-2">{projects.length === 0 && <div className="rounded border border-dashed border-gray-800 p-4 text-xs text-gray-500">No commissioning projects.</div>}{projects.map((project) => <button key={project.id} type="button" onClick={() => setSelectedId(project.id)} className={`w-full rounded border p-3 text-left ${project.id === selectedId ? "border-industrial-600 bg-industrial-950/30" : "border-gray-800 bg-gray-900/50 hover:border-gray-700"}`}><div className="truncate text-sm font-medium text-gray-100">{project.name}</div><div className="mt-1 truncate text-xs text-gray-500">{project.siteId} · {project.changeTicket}</div><span className={`mt-2 inline-flex rounded border px-2 py-0.5 text-[10px] ${stateClass(project.state)}`}>{commissioningStateName(project.state)}</span></button>)}</div>
        </aside>

        <main className="min-w-0 space-y-5">
          {!selected && <div className="rounded-lg border border-dashed border-gray-800 p-12 text-center text-sm text-gray-500">Select or create a commissioning project.</div>}
          {selected && <>
            <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
              <div className="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between"><div><div className="flex flex-wrap items-center gap-2"><h2 className="text-lg font-semibold text-white">{selected.name}</h2><span className={`rounded border px-2 py-0.5 text-[11px] ${stateClass(readiness?.state ?? selected.state)}`}>{commissioningStateName(readiness?.state ?? selected.state)}</span></div><div className="mt-1 text-xs text-gray-400">Site {selected.siteId} · Migration {selected.migrationProjectId} · Engineer {selected.responsibleEngineer}</div></div><button type="button" disabled={busy} onClick={() => void refreshState()} className="rounded border border-cyan-800 px-3 py-2 text-sm text-cyan-300 disabled:opacity-40">Refresh derived state</button></div>
              {readiness && <div className={`mt-4 rounded border p-3 text-sm ${readiness.readyForCutover ? "border-emerald-800/60 bg-emerald-950/20 text-emerald-200" : "border-amber-800/60 bg-amber-950/20 text-amber-200"}`}>{readiness.readyForCutover ? "All commissioning readiness gates required for controlled cutover are satisfied." : `${readiness.blockers.length} readiness blocker(s) remain.`}</div>}
            </section>

            {readiness && <section className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">{readiness.gates.map((gate) => <div key={gate.key} className={`rounded border p-3 ${gatePassed(gate.status) ? "border-emerald-900/50 bg-emerald-950/10" : "border-amber-900/50 bg-amber-950/10"}`}><div className="flex items-center justify-between"><div className="text-sm font-medium text-gray-200">{gate.title}</div>{gatePassed(gate.status) ? <CheckCircle2 size={15} className="text-emerald-400" /> : <AlertTriangle size={15} className="text-amber-400" />}</div><div className={`mt-1 text-[10px] font-semibold uppercase tracking-wide ${gatePassed(gate.status) ? "text-emerald-400" : "text-amber-400"}`}>{commissioningGateStatusName(gate.status)}</div><div className="mt-2 text-xs text-gray-500">{gate.detail}</div>{gate.targetPath && !gatePassed(gate.status) && <Link to={gate.targetPath} className="mt-3 inline-flex items-center gap-1 text-xs text-cyan-300 hover:text-cyan-200">Open owning workspace <ExternalLink size={12} /></Link>}</div>)}</section>}

            <CommissioningChecklist title="FAT evidence" items={fatItems} disabled={busy || commissioningStateName(selected.state) === "Commissioned" || commissioningStateName(selected.state) === "Cancelled"} onChange={updateChecklist} />
            <CommissioningChecklist title="SAT evidence" items={satItems} disabled={busy || commissioningStateName(selected.state) === "Commissioned" || commissioningStateName(selected.state) === "Cancelled"} onChange={updateChecklist} />

            <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="mb-3 flex items-center gap-2"><History size={16} className="text-gray-400" /><h2 className="text-sm font-semibold text-white">Commissioning history</h2></div>{events.length === 0 ? <div className="text-xs text-gray-500">No events recorded.</div> : <div className="space-y-2">{events.map((event) => <div key={event.id} className="rounded border border-gray-800 bg-gray-950/40 p-3"><div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between"><div className="text-xs font-medium text-gray-200">{event.action}</div><div className="text-[10px] text-gray-600">{new Date(event.atUtc).toLocaleString()} · {event.actor}</div></div><div className="mt-1 text-xs text-gray-500">{event.detail}</div></div>)}</div>}</section>

            {hasRole("admin") && commissioningStateName(selected.state) !== "Commissioned" && commissioningStateName(selected.state) !== "Cancelled" && <section className="rounded-lg border border-red-950 bg-red-950/10 p-4"><label className="text-xs text-red-200">Cancel commissioning project<textarea className="input mt-1 min-h-16 w-full" value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} placeholder="Administrative reason for cancelling this project." /></label><button type="button" disabled={busy || cancelReason.trim().length < 5} onClick={() => void cancelProject()} className="mt-2 rounded border border-red-800 px-3 py-2 text-sm text-red-300 disabled:opacity-40">Cancel project</button></section>}
          </>}
        </main>
      </div>
    </div>
  );
}

function CommissioningChecklist({ title, items, disabled, onChange }: { title: string; items: CommissioningChecklistItem[]; disabled: boolean; onChange: (item: CommissioningChecklistItem, completed: boolean) => Promise<void> }) {
  const completed = items.filter((item) => item.completed).length;
  return <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="mb-3 flex items-center justify-between"><div className="flex items-center gap-2"><ClipboardCheck size={16} className="text-cyan-400" /><h2 className="text-sm font-semibold text-white">{title}</h2></div><span className="text-xs text-gray-500">{completed}/{items.length}</span></div><div className="space-y-2">{items.map((item) => <label key={item.id} className={`flex items-start gap-3 rounded border p-3 ${item.completed ? "border-emerald-900/50 bg-emerald-950/10" : "border-gray-800 bg-gray-950/40"}`}><input type="checkbox" className="mt-0.5" disabled={disabled} checked={item.completed} onChange={(e) => void onChange(item, e.target.checked)} /><div><div className="text-xs text-gray-200">{item.title}</div>{item.completedBy && <div className="mt-1 text-[10px] text-gray-600">{item.completedBy} · {item.completedAtUtc ? new Date(item.completedAtUtc).toLocaleString() : ""}</div>}</div></label>)}</div></section>;
}
