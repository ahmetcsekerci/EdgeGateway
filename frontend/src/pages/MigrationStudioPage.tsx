import { useCallback, useEffect, useMemo, useState } from "react";
import {
  Activity,
  AlertTriangle,
  CheckCircle2,
  Database,
  GitCompareArrows,
  Plus,
  RefreshCw,
  Save,
  Trash2,
  Play,
} from "lucide-react";
import { getTags } from "@/api/client";
import type { TagDefinition } from "@/api/types";
import {
  createMigrationProject,
  getMigrationMappings,
  getMigrationParity,
  ingestMigrationReferenceSamples,
  isDraftState,
  isShadowState,
  listMigrationProjects,
  migrationStateName,
  parityStatusName,
  replaceMigrationMappings,
  startMigrationShadow,
  type CreateMigrationProjectInput,
  type MigrationProject,
  type ShadowParityReport,
  type ShadowTagMapping,
} from "@/api/migrations";

const emptyMapping = (): ShadowTagMapping => ({
  legacyTag: "",
  edgeTagId: "",
  absoluteTolerance: 0.01,
  relativeTolerancePercent: 0.1,
  maxAgeSeconds: 10,
  enabled: true,
  engineeringUnit: "",
});

const initialProject: CreateMigrationProjectInput = {
  name: "",
  sourceSystem: "",
  scope: "",
  requiredParityPercent: 99.5,
  requiredCoveragePercent: 100,
};

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

function numberOr(value: string, fallback: number): number {
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : fallback;
}

function stateClass(state: MigrationProject["state"]): string {
  if (isShadowState(state)) return "border-sky-700/60 bg-sky-950/50 text-sky-300";
  if (isDraftState(state)) return "border-gray-700 bg-gray-900 text-gray-300";
  return "border-amber-700/60 bg-amber-950/40 text-amber-300";
}

function parityClass(status: number | string): string {
  const name = parityStatusName(status).toLowerCase();
  if (name === "passing") return "text-emerald-300";
  if (name === "diverged") return "text-red-300";
  return "text-amber-300";
}

export default function MigrationStudioPage() {
  const [projects, setProjects] = useState<MigrationProject[]>([]);
  const [selectedId, setSelectedId] = useState<string>("");
  const [tags, setTags] = useState<TagDefinition[]>([]);
  const [mappings, setMappings] = useState<ShadowTagMapping[]>([]);
  const [parity, setParity] = useState<ShadowParityReport | null>(null);
  const [projectForm, setProjectForm] = useState<CreateMigrationProjectInput>(initialProject);
  const [showCreate, setShowCreate] = useState(false);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [referenceMappingId, setReferenceMappingId] = useState("");
  const [referenceValue, setReferenceValue] = useState("");

  const selected = useMemo(
    () => projects.find((project) => project.id === selectedId) ?? null,
    [projects, selectedId],
  );
  const enabledTags = useMemo(
    () => tags.filter((tag) => tag.enabled).sort((a, b) => a.tagId.localeCompare(b.tagId)),
    [tags],
  );

  const loadProjects = useCallback(async (preferId?: string) => {
    const next = await listMigrationProjects();
    setProjects(next);
    setSelectedId((current) => {
      if (preferId && next.some((project) => project.id === preferId)) return preferId;
      if (current && next.some((project) => project.id === current)) return current;
      return next[0]?.id ?? "";
    });
  }, []);

  const loadSelected = useCallback(async (projectId: string, includeParity = true) => {
    const [nextMappings, nextTags] = await Promise.all([
      getMigrationMappings(projectId),
      getTags(),
    ]);
    setMappings(nextMappings);
    setTags(nextTags);
    if (includeParity) setParity(await getMigrationParity(projectId));
  }, []);

  const refreshAll = useCallback(async () => {
    try {
      setError("");
      await loadProjects();
      if (selectedId) await loadSelected(selectedId);
    } catch (err) {
      setError(errorText(err));
    }
  }, [loadProjects, loadSelected, selectedId]);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        const [nextProjects, nextTags] = await Promise.all([listMigrationProjects(), getTags()]);
        if (cancelled) return;
        setProjects(nextProjects);
        setTags(nextTags);
        setSelectedId(nextProjects[0]?.id ?? "");
      } catch (err) {
        if (!cancelled) setError(errorText(err));
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => { cancelled = true; };
  }, []);

  useEffect(() => {
    if (!selectedId) {
      setMappings([]);
      setParity(null);
      return;
    }
    let cancelled = false;
    (async () => {
      try {
        const [nextMappings, nextParity] = await Promise.all([
          getMigrationMappings(selectedId),
          getMigrationParity(selectedId),
        ]);
        if (!cancelled) {
          setMappings(nextMappings);
          setParity(nextParity);
          setReferenceMappingId((current) => current || nextMappings[0]?.id || "");
        }
      } catch (err) {
        if (!cancelled) setError(errorText(err));
      }
    })();
    return () => { cancelled = true; };
  }, [selectedId]);

  useEffect(() => {
    if (!selected || !isShadowState(selected.state)) return;
    const timer = window.setInterval(() => {
      getMigrationParity(selected.id).then(setParity).catch((err) => setError(errorText(err)));
    }, 4_000);
    return () => window.clearInterval(timer);
  }, [selected]);

  async function createProject() {
    if (!projectForm.name.trim() || !projectForm.sourceSystem.trim()) {
      setError("Project name and legacy/source system are required.");
      return;
    }
    try {
      setBusy(true);
      setError("");
      const created = await createMigrationProject(projectForm);
      await loadProjects(created.id);
      setProjectForm(initialProject);
      setShowCreate(false);
      setNotice("Migration project created. Add and review tag mappings before shadow mode.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  function updateMapping(index: number, patch: Partial<ShadowTagMapping>) {
    setMappings((current) => current.map((mapping, i) => i === index ? { ...mapping, ...patch } : mapping));
  }

  function selectEdgeTag(index: number, edgeTagId: string) {
    const tag = tags.find((candidate) => candidate.tagId === edgeTagId);
    updateMapping(index, { edgeTagId, engineeringUnit: tag?.unit ?? "" });
  }

  async function saveMappings() {
    if (!selected) return;
    if (mappings.length === 0) {
      setError("At least one mapping is required.");
      return;
    }
    if (mappings.some((mapping) => !mapping.legacyTag.trim() || !mapping.edgeTagId.trim())) {
      setError("Every mapping must contain both a legacy tag and an EdgeGateway tag.");
      return;
    }
    try {
      setBusy(true);
      setError("");
      const saved = await replaceMigrationMappings(selected.id, mappings);
      setMappings(saved);
      setReferenceMappingId(saved[0]?.id ?? "");
      setParity(await getMigrationParity(selected.id));
      setNotice("Mappings saved. Verify tolerances and source timestamps before evaluating parity.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function startShadow() {
    if (!selected) return;
    try {
      setBusy(true);
      setError("");
      await startMigrationShadow(selected.id);
      await loadProjects(selected.id);
      setParity(await getMigrationParity(selected.id));
      setNotice("Shadow mode is active. The incumbent SCADA remains authoritative; EdgeGateway is validation-only.");
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  async function submitReferenceSample() {
    if (!selected || !referenceMappingId) return;
    const mapping = mappings.find((candidate) => candidate.id === referenceMappingId);
    const value = Number(referenceValue);
    if (!mapping || !Number.isFinite(value)) {
      setError("Choose a mapping and enter a numeric reference value.");
      return;
    }
    try {
      setBusy(true);
      setError("");
      const result = await ingestMigrationReferenceSamples(selected.id, [{
        legacyTag: mapping.legacyTag,
        value,
        timestamp: new Date().toISOString(),
        quality: "Good",
      }]);
      setParity(await getMigrationParity(selected.id));
      setReferenceValue("");
      setNotice(`${result.accepted} commissioning reference sample accepted.`);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  if (loading) return <div className="p-6 text-sm text-gray-400">Loading migration workspace…</div>;

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 lg:flex-row lg:items-end lg:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-sky-400">
            <GitCompareArrows size={15} /> Brownfield validation
          </div>
          <h1 className="text-2xl font-semibold text-white">Migration Studio</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Run EdgeGateway beside the incumbent SCADA, map equivalent points, ingest legacy reference values and quantify parity before any cutover decision.
          </p>
        </div>
        <div className="flex gap-2">
          <button type="button" onClick={() => void refreshAll()} className="flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800">
            <RefreshCw size={15} /> Refresh
          </button>
          <button type="button" onClick={() => setShowCreate((value) => !value)} className="flex items-center gap-2 rounded bg-industrial-600 px-3 py-2 text-sm text-white hover:bg-industrial-500">
            <Plus size={15} /> New project
          </button>
        </div>
      </header>

      <div className="rounded border border-amber-800/50 bg-amber-950/20 p-3 text-sm text-amber-200">
        <div className="flex gap-2"><AlertTriangle size={17} className="mt-0.5 shrink-0" /><span><b>Validation only:</b> this workspace does not switch control authority. Keep the legacy SCADA operational until an independently reviewed cutover phase is approved.</span></div>
      </div>

      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-900/60 bg-emerald-950/20 px-4 py-3 text-sm text-emerald-300">{notice}</div>}

      {showCreate && <section className="rounded-lg border border-gray-800 bg-gray-900/70 p-4">
        <h2 className="mb-3 text-sm font-semibold text-white">Create migration scope</h2>
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-5">
          <input className="input" placeholder="Project name" value={projectForm.name} onChange={(e) => setProjectForm({ ...projectForm, name: e.target.value })} />
          <input className="input" placeholder="Legacy/source system" value={projectForm.sourceSystem} onChange={(e) => setProjectForm({ ...projectForm, sourceSystem: e.target.value })} />
          <input className="input" placeholder="Scope / line / area" value={projectForm.scope ?? ""} onChange={(e) => setProjectForm({ ...projectForm, scope: e.target.value })} />
          <label className="text-xs text-gray-400">Required parity %<input className="input mt-1 w-full" type="number" min="0" max="100" step="0.1" value={projectForm.requiredParityPercent ?? 99.5} onChange={(e) => setProjectForm({ ...projectForm, requiredParityPercent: numberOr(e.target.value, 99.5) })} /></label>
          <label className="text-xs text-gray-400">Required coverage %<input className="input mt-1 w-full" type="number" min="0" max="100" step="0.1" value={projectForm.requiredCoveragePercent ?? 100} onChange={(e) => setProjectForm({ ...projectForm, requiredCoveragePercent: numberOr(e.target.value, 100) })} /></label>
        </div>
        <div className="mt-3 flex justify-end"><button disabled={busy} type="button" onClick={() => void createProject()} className="rounded bg-industrial-600 px-4 py-2 text-sm text-white disabled:opacity-50">Create project</button></div>
      </section>}

      <div className="grid gap-5 xl:grid-cols-[300px_minmax(0,1fr)]">
        <aside className="rounded-lg border border-gray-800 bg-gray-950/50 p-3">
          <div className="mb-3 flex items-center justify-between"><h2 className="text-sm font-semibold text-white">Migration projects</h2><span className="text-xs text-gray-500">{projects.length}</span></div>
          <div className="space-y-2">
            {projects.length === 0 && <div className="rounded border border-dashed border-gray-800 p-4 text-xs text-gray-500">No migration scopes yet.</div>}
            {projects.map((project) => <button key={project.id} type="button" onClick={() => setSelectedId(project.id)} className={`w-full rounded border p-3 text-left transition ${project.id === selectedId ? "border-industrial-600 bg-industrial-950/30" : "border-gray-800 bg-gray-900/50 hover:border-gray-700"}`}>
              <div className="truncate text-sm font-medium text-gray-100">{project.name}</div>
              <div className="mt-1 truncate text-xs text-gray-500">{project.sourceSystem}</div>
              <span className={`mt-2 inline-flex rounded border px-2 py-0.5 text-[10px] ${stateClass(project.state)}`}>{migrationStateName(project.state)}</span>
            </button>)}
          </div>
        </aside>

        <main className="min-w-0 space-y-5">
          {!selected && <section className="rounded-lg border border-dashed border-gray-800 p-12 text-center text-sm text-gray-500">Create or select a migration project to begin shadow validation.</section>}
          {selected && <>
            <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
              <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
                <div>
                  <div className="flex flex-wrap items-center gap-2"><h2 className="text-lg font-semibold text-white">{selected.name}</h2><span className={`rounded border px-2 py-0.5 text-[11px] ${stateClass(selected.state)}`}>{migrationStateName(selected.state)}</span></div>
                  <p className="mt-1 text-sm text-gray-400">{selected.sourceSystem}{selected.scope ? ` · ${selected.scope}` : ""}</p>
                </div>
                <div className="flex items-center gap-2">
                  <div className="rounded border border-gray-800 px-3 py-2 text-xs text-gray-400">Gate: ≥ {selected.requiredCoveragePercent}% coverage / ≥ {selected.requiredParityPercent}% parity</div>
                  {isDraftState(selected.state) && <button disabled={busy || mappings.length === 0} type="button" onClick={() => void startShadow()} className="flex items-center gap-2 rounded bg-sky-700 px-3 py-2 text-sm text-white disabled:cursor-not-allowed disabled:opacity-40"><Play size={15} /> Start shadow</button>}
                </div>
              </div>
            </section>

            <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
              <div className="mb-3 flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                <div><h2 className="text-sm font-semibold text-white">Tag mapping</h2><p className="text-xs text-gray-500">Map each legacy supervisory point to exactly one enabled EdgeGateway tag.</p></div>
                <div className="flex gap-2"><button type="button" onClick={() => setMappings((current) => [...current, emptyMapping()])} className="flex items-center gap-1 rounded border border-gray-700 px-2.5 py-1.5 text-xs text-gray-300 hover:bg-gray-800"><Plus size={13} /> Row</button><button disabled={busy || mappings.length === 0} type="button" onClick={() => void saveMappings()} className="flex items-center gap-1 rounded bg-industrial-600 px-2.5 py-1.5 text-xs text-white disabled:opacity-40"><Save size={13} /> Save mappings</button></div>
              </div>
              <div className="overflow-x-auto">
                <table className="w-full min-w-[980px] text-left text-xs">
                  <thead className="border-b border-gray-800 text-gray-500"><tr><th className="px-2 py-2">Legacy tag</th><th className="px-2 py-2">EdgeGateway tag</th><th className="px-2 py-2">Abs tol.</th><th className="px-2 py-2">Rel tol. %</th><th className="px-2 py-2">Max age s</th><th className="px-2 py-2">Unit</th><th className="px-2 py-2">Enabled</th><th /></tr></thead>
                  <tbody>{mappings.map((mapping, index) => <tr key={mapping.id ?? `new-${index}`} className="border-b border-gray-800/70">
                    <td className="p-2"><input className="input w-full" value={mapping.legacyTag} onChange={(e) => updateMapping(index, { legacyTag: e.target.value })} placeholder="PLC1.TANK01.LEVEL" /></td>
                    <td className="p-2"><select className="input w-full" value={mapping.edgeTagId} onChange={(e) => selectEdgeTag(index, e.target.value)}><option value="">Select tag…</option>{enabledTags.map((tag) => <option key={tag.tagId} value={tag.tagId}>{tag.tagId}{tag.name ? ` — ${tag.name}` : ""}</option>)}</select></td>
                    <td className="p-2"><input className="input w-24" type="number" min="0" step="any" value={mapping.absoluteTolerance} onChange={(e) => updateMapping(index, { absoluteTolerance: numberOr(e.target.value, 0) })} /></td>
                    <td className="p-2"><input className="input w-24" type="number" min="0" step="any" value={mapping.relativeTolerancePercent} onChange={(e) => updateMapping(index, { relativeTolerancePercent: numberOr(e.target.value, 0) })} /></td>
                    <td className="p-2"><input className="input w-24" type="number" min="1" max="3600" value={mapping.maxAgeSeconds} onChange={(e) => updateMapping(index, { maxAgeSeconds: numberOr(e.target.value, 10) })} /></td>
                    <td className="p-2"><input className="input w-20" value={mapping.engineeringUnit} onChange={(e) => updateMapping(index, { engineeringUnit: e.target.value })} /></td>
                    <td className="p-2"><input aria-label={`Enable ${mapping.legacyTag || `mapping ${index + 1}`}`} type="checkbox" checked={mapping.enabled} onChange={(e) => updateMapping(index, { enabled: e.target.checked })} /></td>
                    <td className="p-2"><button aria-label="Remove mapping" type="button" onClick={() => setMappings((current) => current.filter((_, i) => i !== index))} className="rounded p-1.5 text-gray-500 hover:bg-red-950/40 hover:text-red-300"><Trash2 size={14} /></button></td>
                  </tr>)}</tbody>
                </table>
                {mappings.length === 0 && <div className="p-5 text-center text-xs text-gray-500">No mappings configured. Add a row, choose an enabled Edge tag and define tolerances.</div>}
              </div>
            </section>

            {isShadowState(selected.state) && <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
              <div className="mb-3 flex items-center gap-2"><Database size={16} className="text-sky-400" /><div><h2 className="text-sm font-semibold text-white">Reference feed commissioning</h2><p className="text-xs text-gray-500">Manual samples are for commissioning the parity pipeline. Production migration should feed source timestamps from the incumbent system or a controlled collector.</p></div></div>
              <div className="flex flex-col gap-2 md:flex-row">
                <select className="input min-w-0 flex-1" value={referenceMappingId} onChange={(e) => setReferenceMappingId(e.target.value)}><option value="">Select legacy point…</option>{mappings.filter((mapping) => mapping.enabled && mapping.id).map((mapping) => <option key={mapping.id} value={mapping.id}>{mapping.legacyTag} → {mapping.edgeTagId}</option>)}</select>
                <input className="input md:w-48" type="number" step="any" value={referenceValue} onChange={(e) => setReferenceValue(e.target.value)} placeholder="Legacy value" />
                <button disabled={busy || !referenceMappingId || !referenceValue} type="button" onClick={() => void submitReferenceSample()} className="rounded border border-sky-700 bg-sky-950/30 px-3 py-2 text-sm text-sky-200 disabled:opacity-40">Send Good sample</button>
              </div>
            </section>}

            <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
              <div className="mb-3 flex items-center justify-between"><div className="flex items-center gap-2"><Activity size={16} className="text-industrial-400" /><div><h2 className="text-sm font-semibold text-white">Shadow parity</h2><p className="text-xs text-gray-500">Live comparison of the latest reference and EdgeGateway values.</p></div></div>{parity && <span className="text-[10px] text-gray-600">Updated {new Date(parity.generatedAt).toLocaleTimeString()}</span>}</div>
              {!parity && <div className="rounded border border-dashed border-gray-800 p-6 text-center text-xs text-gray-500">Parity report not available yet.</div>}
              {parity && <>
                <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
                  <Metric label="Coverage" value={`${parity.coveragePercent.toFixed(2)}%`} sub={`required ${parity.requiredCoveragePercent}%`} pass={parity.coveragePercent >= parity.requiredCoveragePercent} />
                  <Metric label="Parity" value={`${parity.parityPercent.toFixed(2)}%`} sub={`required ${parity.requiredParityPercent}%`} pass={parity.parityPercent >= parity.requiredParityPercent} />
                  <Metric label="Comparable" value={`${parity.comparableCount}/${parity.mappingCount}`} sub={`${parity.passingCount} passing · ${parity.divergedCount} diverged`} pass={parity.comparableCount === parity.mappingCount && parity.mappingCount > 0} />
                  <Metric label="Cutover gate" value={parity.meetsCutoverGate ? "PASS" : "BLOCKED"} sub="validation gate only" pass={parity.meetsCutoverGate} />
                </div>
                <div className="mt-4 overflow-x-auto">
                  <table className="w-full min-w-[850px] text-left text-xs"><thead className="border-b border-gray-800 text-gray-500"><tr><th className="px-2 py-2">Legacy</th><th className="px-2 py-2">Edge</th><th className="px-2 py-2">Status</th><th className="px-2 py-2">Reference</th><th className="px-2 py-2">Edge value</th><th className="px-2 py-2">Abs error</th><th className="px-2 py-2">Allowed</th><th className="px-2 py-2">Detail</th></tr></thead><tbody>{parity.items.map((item) => <tr key={item.mappingId} className="border-b border-gray-800/70"><td className="px-2 py-2 font-mono text-gray-300">{item.legacyTag}</td><td className="px-2 py-2 font-mono text-gray-400">{item.edgeTagId}</td><td className={`px-2 py-2 font-medium ${parityClass(item.status)}`}>{parityStatusName(item.status)}</td><td className="px-2 py-2">{item.referenceValue ?? "—"} {item.engineeringUnit}</td><td className="px-2 py-2">{item.edgeValue ?? "—"} {item.engineeringUnit}</td><td className="px-2 py-2">{item.absoluteError?.toPrecision(5) ?? "—"}</td><td className="px-2 py-2">{item.allowedError.toPrecision(5)}</td><td className="max-w-[280px] truncate px-2 py-2 text-gray-500" title={item.detail ?? undefined}>{item.detail ?? "—"}</td></tr>)}</tbody></table>
                </div>
              </>}
            </section>
          </>}
        </main>
      </div>
    </div>
  );
}

function Metric({ label, value, sub, pass }: { label: string; value: string; sub: string; pass: boolean }) {
  return <div className="rounded border border-gray-800 bg-gray-950/60 p-3"><div className="flex items-center justify-between text-xs text-gray-500"><span>{label}</span>{pass ? <CheckCircle2 size={14} className="text-emerald-400" /> : <AlertTriangle size={14} className="text-amber-400" />}</div><div className={`mt-2 text-xl font-semibold ${pass ? "text-emerald-300" : "text-amber-200"}`}>{value}</div><div className="mt-1 text-[10px] text-gray-600">{sub}</div></div>;
}
