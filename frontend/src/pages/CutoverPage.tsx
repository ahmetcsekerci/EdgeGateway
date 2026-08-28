import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  CalendarClock,
  CheckCircle2,
  ClipboardCheck,
  History,
  RefreshCw,
  RotateCcw,
  ShieldCheck,
  Siren,
} from "lucide-react";
import { useAuth } from "@/auth/AuthContext";
import {
  CutoverChecklistPhase,
  CutoverState,
  acceptCutover,
  approveCutover,
  cancelCutover,
  confirmCutoverAuthorityTransfer,
  createCutoverPlan,
  cutoverStateIs,
  cutoverStateName,
  getCutoverEvents,
  getCutoverPlan,
  markCutoverReady,
  qualifyCutoverShadow,
  rollbackCutover,
  startCutover,
  updateCutoverChecklist,
  type CreateCutoverInput,
  type CutoverChecklistItem,
  type CutoverEvent,
  type CutoverPlan,
} from "@/api/cutover";
import {
  isShadowState,
  getMigrationParity,
  listMigrationProjects,
  migrationStateName,
  type MigrationProject,
  type ShadowParityReport,
} from "@/api/migrations";

function localDateTimeValue(date: Date): string {
  const shifted = new Date(date.getTime() - date.getTimezoneOffset() * 60_000);
  return shifted.toISOString().slice(0, 16);
}

function initialWindow(): Pick<CreateCutoverInput, "plannedWindowStartUtc" | "plannedWindowEndUtc"> {
  const start = new Date(Date.now() + 30 * 60_000);
  const end = new Date(start.getTime() + 90 * 60_000);
  return {
    plannedWindowStartUtc: localDateTimeValue(start),
    plannedWindowEndUtc: localDateTimeValue(end),
  };
}

function stateClass(state: CutoverPlan["state"]): string {
  if (cutoverStateIs(state, CutoverState.Accepted, "Accepted")) return "border-emerald-700/60 bg-emerald-950/30 text-emerald-300";
  if (cutoverStateIs(state, CutoverState.RolledBack, "RolledBack") || cutoverStateIs(state, CutoverState.Cancelled, "Cancelled")) return "border-gray-700 bg-gray-900 text-gray-400";
  if (cutoverStateIs(state, CutoverState.CutoverInProgress, "CutoverInProgress")) return "border-red-700/60 bg-red-950/30 text-red-300";
  if (cutoverStateIs(state, CutoverState.PostCutoverValidation, "PostCutoverValidation")) return "border-amber-700/60 bg-amber-950/30 text-amber-300";
  return "border-sky-700/60 bg-sky-950/30 text-sky-300";
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

export default function CutoverPage() {
  const { user, hasRole } = useAuth();
  const [projects, setProjects] = useState<MigrationProject[]>([]);
  const [projectId, setProjectId] = useState("");
  const [plan, setPlan] = useState<CutoverPlan | null>(null);
  const [liveParity, setLiveParity] = useState<ShadowParityReport | null>(null);
  const [events, setEvents] = useState<CutoverEvent[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [authorityNote, setAuthorityNote] = useState("");
  const [rollbackReason, setRollbackReason] = useState("");
  const [cancelReason, setCancelReason] = useState("");
  const windowDefaults = useMemo(() => initialWindow(), []);
  const [form, setForm] = useState<CreateCutoverInput>({
    responsibleEngineer: user?.fullName ?? "",
    changeTicket: "",
    plannedWindowStartUtc: windowDefaults.plannedWindowStartUtc,
    plannedWindowEndUtc: windowDefaults.plannedWindowEndUtc,
    externalAuthorityTransferProcedure: "",
    rollbackPlan: "",
  });

  const selectedProject = useMemo(
    () => projects.find((project) => project.id === projectId) ?? null,
    [projects, projectId],
  );
  const isAdmin = hasRole("admin");

  const loadPlan = useCallback(async (id: string) => {
    const [current, currentParity] = await Promise.all([getCutoverPlan(id), getMigrationParity(id)]);
    setPlan(current);
    setLiveParity(currentParity);
    setEvents(current ? await getCutoverEvents(id) : []);
  }, []);

  const load = useCallback(async () => {
    try {
      setBusy(true);
      setError("");
      const nextProjects = await listMigrationProjects();
      setProjects(nextProjects);
      const nextId = projectId && nextProjects.some((project) => project.id === projectId)
        ? projectId
        : nextProjects.find((project) => isShadowState(project.state))?.id ?? nextProjects[0]?.id ?? "";
      setProjectId(nextId);
      if (nextId) await loadPlan(nextId);
      else {
        setPlan(null);
        setEvents([]);
      }
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }, [loadPlan, projectId]);

  useEffect(() => { void load(); }, []); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (!projectId) return;
    void (async () => {
      try {
        setError("");
        await loadPlan(projectId);
      } catch (err) {
        setError(errorText(err));
      }
    })();
  }, [projectId, loadPlan]);

  useEffect(() => {
    if (!projectId || !selectedProject || !isShadowState(selectedProject.state)) return;
    const timer = window.setInterval(() => {
      getMigrationParity(projectId).then(setLiveParity).catch((err) => setError(errorText(err)));
    }, 4_000);
    return () => window.clearInterval(timer);
  }, [projectId, selectedProject]);

  async function run(action: () => Promise<CutoverPlan>, success: string) {
    try {
      setBusy(true);
      setError("");
      setNotice("");
      const updated = await action();
      setPlan(updated);
      setLiveParity(await getMigrationParity(updated.migrationProjectId));
      setEvents(await getCutoverEvents(updated.migrationProjectId));
      setNotice(success);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function createPlan() {
    if (!projectId) return;
    const start = new Date(form.plannedWindowStartUtc);
    const end = new Date(form.plannedWindowEndUtc);
    if (!Number.isFinite(start.getTime()) || !Number.isFinite(end.getTime())) {
      setError("Valid cutover window dates are required.");
      return;
    }
    await run(() => createCutoverPlan(projectId, {
      ...form,
      plannedWindowStartUtc: start.toISOString(),
      plannedWindowEndUtc: end.toISOString(),
    }), "Cutover plan created. Qualify live shadow evidence before approval preparation.");
  }

  async function setChecklist(item: CutoverChecklistItem, completed: boolean) {
    await run(
      () => updateCutoverChecklist(projectId, item.id, completed, item.note ?? undefined),
      completed ? `Checklist completed: ${item.title}` : `Checklist reopened: ${item.title}`,
    );
  }

  const preItems = plan?.checklist.filter((item) =>
    Number(item.phase) === CutoverChecklistPhase.PreCutover || String(item.phase).toLowerCase() === "precutover") ?? [];
  const postItems = plan?.checklist.filter((item) =>
    Number(item.phase) === CutoverChecklistPhase.PostCutover || String(item.phase).toLowerCase() === "postcutover") ?? [];

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 xl:flex-row xl:items-end xl:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-amber-400">
            <ShieldCheck size={15} /> Brownfield controlled transition
          </div>
          <h1 className="text-2xl font-semibold text-white">Cutover Orchestrator</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Convert shadow-validation evidence into a reviewed maintenance-window procedure, human approval, field authority-transfer confirmation and post-cutover acceptance.
          </p>
        </div>
        <button type="button" disabled={busy} onClick={() => void load()} className="flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800 disabled:opacity-50">
          <RefreshCw size={15} className={busy ? "animate-spin" : ""} /> Refresh
        </button>
      </header>

      <div className="rounded border border-red-900/60 bg-red-950/20 p-3 text-sm text-red-200">
        <div className="flex items-start gap-2"><Siren size={18} className="mt-0.5 shrink-0" /><span><b>Orchestration only.</b> EdgeGateway does not transfer PLC/control authority in this workflow. The authority change and any rollback are external field procedures performed and confirmed by responsible personnel.</span></div>
      </div>

      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-900/60 bg-emerald-950/20 px-4 py-3 text-sm text-emerald-300">{notice}</div>}

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <label className="mb-1 block text-xs font-medium text-gray-400">Migration project</label>
        <select className="input w-full max-w-2xl" value={projectId} onChange={(event) => setProjectId(event.target.value)}>
          <option value="">Select migration project…</option>
          {projects.map((project) => <option key={project.id} value={project.id}>{project.name} — {migrationStateName(project.state)} — {project.sourceSystem}</option>)}
        </select>
        {selectedProject && <div className="mt-2 text-xs text-gray-500">Scope: {selectedProject.scope || "—"} · required coverage {selectedProject.requiredCoveragePercent}% · required parity {selectedProject.requiredParityPercent}%</div>}
      </section>

      {selectedProject && !plan && (
        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-4">
            <h2 className="text-sm font-semibold text-white">Create controlled cutover plan</h2>
            <p className="mt-1 text-xs text-gray-500">A plan can be created only while the migration project remains in Shadow.</p>
          </div>
          <div className="grid gap-3 lg:grid-cols-2">
            <label className="text-xs text-gray-400">Responsible engineer<input className="input mt-1 w-full" value={form.responsibleEngineer} onChange={(e) => setForm({ ...form, responsibleEngineer: e.target.value })} /></label>
            <label className="text-xs text-gray-400">Change ticket<input className="input mt-1 w-full" placeholder="CHG-2026-0042" value={form.changeTicket} onChange={(e) => setForm({ ...form, changeTicket: e.target.value })} /></label>
            <label className="text-xs text-gray-400">Window start<input className="input mt-1 w-full" type="datetime-local" value={form.plannedWindowStartUtc} onChange={(e) => setForm({ ...form, plannedWindowStartUtc: e.target.value })} /></label>
            <label className="text-xs text-gray-400">Window end<input className="input mt-1 w-full" type="datetime-local" value={form.plannedWindowEndUtc} onChange={(e) => setForm({ ...form, plannedWindowEndUtc: e.target.value })} /></label>
            <label className="text-xs text-gray-400 lg:col-span-2">External control-authority transfer procedure<textarea className="input mt-1 min-h-28 w-full" placeholder="Describe the reviewed field procedure, responsible people, physical/network changes and verification points. EdgeGateway will not execute this procedure." value={form.externalAuthorityTransferProcedure} onChange={(e) => setForm({ ...form, externalAuthorityTransferProcedure: e.target.value })} /></label>
            <label className="text-xs text-gray-400 lg:col-span-2">Rollback plan<textarea className="input mt-1 min-h-28 w-full" placeholder="Define trigger criteria, rollback owner, steps to restore incumbent authority and validation after rollback." value={form.rollbackPlan} onChange={(e) => setForm({ ...form, rollbackPlan: e.target.value })} /></label>
          </div>
          <div className="mt-4 flex justify-end"><button type="button" disabled={busy || !isShadowState(selectedProject.state)} onClick={() => void createPlan()} className="rounded bg-industrial-600 px-4 py-2 text-sm text-white disabled:opacity-40">Create cutover plan</button></div>
        </section>
      )}

      {plan && <>
        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="flex flex-col gap-3 xl:flex-row xl:items-start xl:justify-between">
            <div>
              <div className="flex flex-wrap items-center gap-2"><h2 className="text-lg font-semibold text-white">{selectedProject?.name ?? plan.migrationProjectId}</h2><span className={`rounded border px-2 py-0.5 text-[11px] ${stateClass(plan.state)}`}>{cutoverStateName(plan.state)}</span></div>
              <div className="mt-2 text-xs text-gray-400">Engineer: <span className="text-gray-200">{plan.responsibleEngineer}</span> · Ticket: <span className="font-mono text-gray-200">{plan.changeTicket}</span></div>
              <div className="mt-1 flex items-center gap-1 text-xs text-gray-500"><CalendarClock size={13} /> {new Date(plan.plannedWindowStartUtc).toLocaleString()} → {new Date(plan.plannedWindowEndUtc).toLocaleString()}</div>
            </div>
            <div className="text-right text-[10px] text-gray-600">plan <span className="font-mono">{plan.id}</span></div>
          </div>
          <div className="mt-4 grid gap-3 lg:grid-cols-2">
            <div className="rounded border border-gray-800 bg-gray-950/50 p-3"><div className="text-[10px] font-semibold uppercase tracking-wide text-gray-500">External authority procedure</div><p className="mt-2 whitespace-pre-wrap text-xs text-gray-300">{plan.externalAuthorityTransferProcedure}</p></div>
            <div className="rounded border border-gray-800 bg-gray-950/50 p-3"><div className="text-[10px] font-semibold uppercase tracking-wide text-gray-500">Rollback plan</div><p className="mt-2 whitespace-pre-wrap text-xs text-gray-300">{plan.rollbackPlan}</p></div>
          </div>
        </section>

        <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <Evidence label="Live coverage" value={liveParity ? `${liveParity.coveragePercent.toFixed(2)}%` : "—"} pass={liveParity?.meetsCutoverGate ?? false} />
          <Evidence label="Live parity" value={liveParity ? `${liveParity.parityPercent.toFixed(2)}%` : "—"} pass={liveParity?.meetsCutoverGate ?? false} />
          <Evidence label="Approval evidence" value={plan.approvalEvidence ? `${plan.approvalEvidence.parityPercent.toFixed(2)}%` : "Not frozen"} pass={plan.approvalEvidence?.meetsCutoverGate ?? false} />
          <Evidence label="Live comparable points" value={liveParity ? `${liveParity.passingCount}/${liveParity.comparableCount}` : "—"} pass={!!liveParity && liveParity.comparableCount > 0 && liveParity.passingCount === liveParity.comparableCount} />
        </section>
        {plan.latestEvidence && <div className="-mt-2 text-right text-[10px] text-gray-600">Last captured cutover evidence: {plan.latestEvidence.parityPercent.toFixed(2)}% parity at {new Date(plan.latestEvidence.capturedAtUtc).toLocaleString()}</div>}

        <Checklist title="Pre-cutover checklist" items={preItems} disabled={!canEditPre(plan.state) || busy} onChange={setChecklist} />
        <Checklist title="Post-cutover validation" items={postItems} disabled={!cutoverStateIs(plan.state, CutoverState.PostCutoverValidation, "PostCutoverValidation") || busy} onChange={setChecklist} />

        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <h2 className="mb-3 text-sm font-semibold text-white">State actions</h2>
          <div className="flex flex-wrap gap-2">
            {(cutoverStateIs(plan.state, CutoverState.Draft, "Draft") || cutoverStateIs(plan.state, CutoverState.ShadowQualified, "ShadowQualified")) && <ActionButton busy={busy} onClick={() => void run(() => qualifyCutoverShadow(projectId), "Shadow parity evidence qualified.")}>Qualify shadow evidence</ActionButton>}
            {cutoverStateIs(plan.state, CutoverState.ShadowQualified, "ShadowQualified") && <ActionButton busy={busy} onClick={() => void run(() => markCutoverReady(projectId), "Cutover is ready for independent approval.")}>Ready for approval</ActionButton>}
            {cutoverStateIs(plan.state, CutoverState.ReadyForApproval, "ReadyForApproval") && isAdmin && <ActionButton busy={busy} onClick={() => void run(() => approveCutover(projectId), "Cutover approved; approval parity evidence is now frozen.")}>Approve cutover</ActionButton>}
            {cutoverStateIs(plan.state, CutoverState.ReadyForApproval, "ReadyForApproval") && !isAdmin && <span className="rounded border border-amber-800/60 bg-amber-950/20 px-3 py-2 text-xs text-amber-300">Admin approval required</span>}
            {cutoverStateIs(plan.state, CutoverState.Approved, "Approved") && <ActionButton busy={busy} danger onClick={() => void run(() => startCutover(projectId), "Cutover window started. Execute the reviewed external field procedure; EdgeGateway has not transferred control authority.")}>Start approved window</ActionButton>}
          </div>

          {cutoverStateIs(plan.state, CutoverState.CutoverInProgress, "CutoverInProgress") && <div className="mt-4 rounded border border-red-900/60 bg-red-950/20 p-3">
            <label className="text-xs text-red-200">External authority-transfer confirmation<textarea className="input mt-1 min-h-20 w-full" value={authorityNote} onChange={(e) => setAuthorityNote(e.target.value)} placeholder="Confirm who executed the external field procedure, what changed, and what was verified." /></label>
            <div className="mt-2 flex flex-wrap gap-2"><button type="button" disabled={busy || authorityNote.trim().length < 10} onClick={() => void run(() => confirmCutoverAuthorityTransfer(projectId, authorityNote), "External field authority-transfer completion recorded. Begin post-cutover validation.")} className="rounded bg-red-700 px-3 py-2 text-sm text-white disabled:opacity-40">Confirm external transfer completed</button></div>
          </div>}

          {cutoverStateIs(plan.state, CutoverState.PostCutoverValidation, "PostCutoverValidation") && <div className="mt-4 flex flex-wrap gap-2">
            {isAdmin ? <ActionButton busy={busy} onClick={() => void run(() => acceptCutover(projectId), "Cutover accepted and migration project marked Approved.")}>Accept cutover</ActionButton> : <span className="rounded border border-amber-800/60 bg-amber-950/20 px-3 py-2 text-xs text-amber-300">Complete post-cutover checklist; Admin acceptance required</span>}
          </div>}

          {(cutoverStateIs(plan.state, CutoverState.CutoverInProgress, "CutoverInProgress") || cutoverStateIs(plan.state, CutoverState.PostCutoverValidation, "PostCutoverValidation") || cutoverStateIs(plan.state, CutoverState.Accepted, "Accepted")) && <div className="mt-4 border-t border-gray-800 pt-4">
            <label className="text-xs text-gray-400">Rollback confirmation / reason<textarea className="input mt-1 min-h-16 w-full" value={rollbackReason} onChange={(e) => setRollbackReason(e.target.value)} placeholder="Record why the external rollback plan was executed." /></label>
            <button type="button" disabled={busy || rollbackReason.trim().length < 10} onClick={() => void run(() => rollbackCutover(projectId, rollbackReason), "External rollback execution recorded; migration returned to Shadow.")} className="mt-2 flex items-center gap-2 rounded border border-red-800 px-3 py-2 text-sm text-red-300 disabled:opacity-40"><RotateCcw size={14} /> Confirm rollback executed</button>
          </div>}

          {isAdmin && canCancel(plan.state) && <div className="mt-4 border-t border-gray-800 pt-4">
            <label className="text-xs text-gray-400">Cancel plan<textarea className="input mt-1 min-h-16 w-full" value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} placeholder="Reason for cancelling this cutover plan." /></label>
            <button type="button" disabled={busy || cancelReason.trim().length < 5} onClick={() => void run(() => cancelCutover(projectId, cancelReason), "Cutover plan cancelled.")} className="mt-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 disabled:opacity-40">Cancel plan</button>
          </div>}
        </section>

        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-3 flex items-center gap-2"><History size={16} className="text-gray-400" /><h2 className="text-sm font-semibold text-white">Cutover event history</h2></div>
          {events.length === 0 ? <div className="text-xs text-gray-500">No events recorded.</div> : <div className="space-y-2">{events.map((event) => <div key={event.id} className="rounded border border-gray-800 bg-gray-950/40 p-3"><div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between"><div className="text-xs font-medium text-gray-200">{event.action} · {event.fromState} → {event.toState}</div><div className="text-[10px] text-gray-600">{new Date(event.atUtc).toLocaleString()} · {event.actor}</div></div><div className="mt-1 text-xs text-gray-500">{event.detail}</div></div>)}</div>}
        </section>
      </>}
    </div>
  );
}

function Evidence({ label, value, pass }: { label: string; value: string; pass: boolean }) {
  return <div className="rounded border border-gray-800 bg-gray-900/60 p-3"><div className="flex items-center justify-between text-xs text-gray-500"><span>{label}</span>{pass ? <CheckCircle2 size={14} className="text-emerald-400" /> : <AlertTriangle size={14} className="text-amber-400" />}</div><div className={`mt-2 text-lg font-semibold ${pass ? "text-emerald-300" : "text-amber-200"}`}>{value}</div></div>;
}

function Checklist({ title, items, disabled, onChange }: { title: string; items: CutoverChecklistItem[]; disabled: boolean; onChange: (item: CutoverChecklistItem, completed: boolean) => Promise<void> }) {
  const complete = items.filter((item) => item.completed).length;
  return <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="mb-3 flex items-center justify-between"><div className="flex items-center gap-2"><ClipboardCheck size={16} className="text-sky-400" /><h2 className="text-sm font-semibold text-white">{title}</h2></div><span className="text-xs text-gray-500">{complete}/{items.length}</span></div><div className="space-y-2">{items.map((item) => <label key={item.id} className={`flex items-start gap-3 rounded border p-3 ${item.completed ? "border-emerald-900/50 bg-emerald-950/10" : "border-gray-800 bg-gray-950/40"}`}><input type="checkbox" className="mt-0.5" disabled={disabled} checked={item.completed} onChange={(e) => void onChange(item, e.target.checked)} /><div className="min-w-0"><div className="text-xs text-gray-200">{item.title}</div>{item.completedBy && <div className="mt-1 text-[10px] text-gray-600">{item.completedBy} · {item.completedAtUtc ? new Date(item.completedAtUtc).toLocaleString() : ""}</div>}</div></label>)}</div></section>;
}

function ActionButton({ children, busy, danger = false, onClick }: { children: React.ReactNode; busy: boolean; danger?: boolean; onClick: () => void }) {
  return <button type="button" disabled={busy} onClick={onClick} className={`rounded px-3 py-2 text-sm text-white disabled:opacity-40 ${danger ? "bg-red-700 hover:bg-red-600" : "bg-industrial-600 hover:bg-industrial-500"}`}>{children}</button>;
}

function canEditPre(state: CutoverPlan["state"]): boolean {
  return cutoverStateIs(state, CutoverState.Draft, "Draft") || cutoverStateIs(state, CutoverState.ShadowQualified, "ShadowQualified") || cutoverStateIs(state, CutoverState.ReadyForApproval, "ReadyForApproval");
}

function canCancel(state: CutoverPlan["state"]): boolean {
  return canEditPre(state) || cutoverStateIs(state, CutoverState.Approved, "Approved");
}
