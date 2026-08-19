import { useMemo, useState } from "react";
import { AlertTriangle, Brain, CheckCircle2, ExternalLink, Search, ShieldCheck } from "lucide-react";
import { investigateOperations, type OperationsInvestigationResult } from "@/api/operationsAdvisor";

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

export default function OperationsInvestigationPage() {
  const [question, setQuestion] = useState("What changed before the latest operational incident?");
  const [hours, setHours] = useState(24);
  const [assetId, setAssetId] = useState("");
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [result, setResult] = useState<OperationsInvestigationResult | null>(null);

  const citedIds = useMemo(
    () => new Set(result?.advisory.citations.map((citation) => citation.id) ?? []),
    [result],
  );

  async function investigate() {
    if (!question.trim()) {
      setError("Enter an investigation question.");
      return;
    }
    try {
      setLoading(true);
      setError("");
      const to = new Date();
      const from = new Date(to.getTime() - hours * 60 * 60 * 1000);
      setResult(await investigateOperations({
        question: question.trim(),
        from: from.toISOString(),
        to: to.toISOString(),
        assetId: assetId.trim() || undefined,
        maximumEvidence: 500,
      }));
    } catch (err) {
      setError(errorText(err));
      setResult(null);
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="space-y-5">
      <header>
        <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-violet-400">
          <Brain size={15} /> Evidence-bounded advisory
        </div>
        <h1 className="text-2xl font-semibold text-white">Operations Advisor</h1>
        <p className="mt-1 max-w-3xl text-sm text-gray-400">
          Investigate incidents and alarms with bounded, cited evidence. This feature can suggest hypotheses only; it cannot execute control actions or authorize operational changes.
        </p>
      </header>

      <div className="rounded border border-amber-800/50 bg-amber-950/20 p-3 text-sm text-amber-200">
        <div className="flex gap-2"><ShieldCheck size={17} className="mt-0.5 shrink-0" /><span><b>Human-in-the-loop:</b> validate every hypothesis against the cited plant evidence, procedures, permits and safety controls before acting.</span></div>
      </div>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <div className="grid gap-3 lg:grid-cols-[minmax(0,1fr)_160px_220px_auto] lg:items-end">
          <label className="text-xs text-gray-500">Question
            <textarea className="input mt-1 min-h-[84px] w-full resize-y" value={question} onChange={(event) => setQuestion(event.target.value)} maxLength={1000} />
          </label>
          <label className="text-xs text-gray-500">Evidence window
            <select className="input mt-1 w-full" value={hours} onChange={(event) => setHours(Number(event.target.value))}>
              <option value={6}>Last 6 hours</option>
              <option value={24}>Last 24 hours</option>
              <option value={72}>Last 3 days</option>
              <option value={168}>Last 7 days</option>
              <option value={720}>Last 30 days</option>
            </select>
          </label>
          <label className="text-xs text-gray-500">Asset ID
            <input className="input mt-1 w-full" value={assetId} onChange={(event) => setAssetId(event.target.value)} placeholder="Optional exact asset" />
          </label>
          <button type="button" disabled={loading || !question.trim()} onClick={() => void investigate()} className="flex h-[42px] items-center justify-center gap-2 rounded bg-violet-700 px-4 text-sm font-medium text-white hover:bg-violet-600 disabled:opacity-50">
            <Search size={15} /> {loading ? "Investigating…" : "Investigate"}
          </button>
        </div>
        {error && <div className="mt-3 rounded border border-red-900/60 bg-red-950/30 px-3 py-2 text-sm text-red-300">{error}</div>}
      </section>

      {result && <>
        <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <Metric label="Evidence" value={String(result.context.evidence.length)} detail="bounded records supplied" ok={result.context.evidence.length > 0} />
          <Metric label="Coverage" value={`${(result.context.coverage * 100).toFixed(1)}%`} detail={result.context.coverageGaps[0] ?? "No bounded-context gap reported"} ok={result.context.coverage === 1} />
          <Metric label="Confidence" value={`${(result.advisory.confidence * 100).toFixed(0)}%`} detail="provider-reported, not a safety rating" ok={result.advisory.confidence >= 0.5} />
          <Metric label="Citations used" value={String(result.advisory.citations.length)} detail={`${result.advisory.hypotheses.length} hypotheses`} ok={result.advisory.hypotheses.length === 0 || result.advisory.citations.length > 0} />
        </div>

        <div className="grid gap-5 xl:grid-cols-2">
          <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
            <h2 className="text-sm font-semibold text-white">Observed facts</h2>
            <p className="mt-1 text-xs text-gray-500">Statements returned by the advisory provider; verify against citations below.</p>
            <div className="mt-3 space-y-2">
              {result.advisory.observedFacts.length === 0 && <Empty text="No observed facts were produced." />}
              {result.advisory.observedFacts.map((fact, index) => <div key={`${index}-${fact}`} className="rounded border border-gray-800 bg-gray-950/50 p-3 text-sm text-gray-300">{fact}</div>)}
            </div>
          </section>

          <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
            <h2 className="text-sm font-semibold text-white">Hypotheses</h2>
            <p className="mt-1 text-xs text-gray-500">Possible explanations, never control instructions.</p>
            <div className="mt-3 space-y-2">
              {result.advisory.hypotheses.length === 0 && <Empty text="No hypothesis was produced. This is the expected fail-safe result when evidence/provider support is insufficient." />}
              {result.advisory.hypotheses.map((hypothesis, index) => <div key={`${index}-${hypothesis}`} className="rounded border border-violet-900/50 bg-violet-950/20 p-3 text-sm text-violet-100"><div className="flex gap-2"><Brain size={15} className="mt-0.5 shrink-0 text-violet-400" /><span>{hypothesis}</span></div></div>)}
            </div>
          </section>
        </div>

        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-3"><h2 className="text-sm font-semibold text-white">Evidence ledger</h2><p className="mt-1 text-xs text-gray-500">Only these persisted records were available to the investigation context. Purple rows were cited by the advisory response.</p></div>
          <div className="space-y-2">
            {result.context.evidence.length === 0 && <Empty text="No incident or alarm evidence was available in the requested window." />}
            {result.context.evidence.map((evidence) => <div key={evidence.id} className={`rounded border p-3 ${citedIds.has(evidence.id) ? "border-violet-800/60 bg-violet-950/20" : "border-gray-800 bg-gray-950/40"}`}>
              <div className="flex flex-col gap-1 sm:flex-row sm:items-center sm:justify-between"><div className="flex items-center gap-2"><span className="rounded border border-gray-700 px-1.5 py-0.5 text-[10px] uppercase text-gray-400">{evidence.kind}</span><span className="font-mono text-[11px] text-gray-500">{evidence.id}</span>{citedIds.has(evidence.id) && <span className="text-[10px] font-medium text-violet-300">CITED</span>}</div><span className="text-[10px] text-gray-600">{new Date(evidence.at).toLocaleString()}</span></div>
              <div className="mt-2 text-sm text-gray-300">{evidence.summary}</div>
              <a href={evidence.sourcePath} className="mt-2 inline-flex items-center gap-1 text-[11px] text-industrial-400 hover:text-industrial-300"><ExternalLink size={11} /> {evidence.sourcePath}</a>
            </div>)}
          </div>
        </section>

        <section className="rounded-lg border border-amber-800/50 bg-amber-950/20 p-4">
          <h2 className="flex items-center gap-2 text-sm font-semibold text-amber-200"><AlertTriangle size={16} /> Human review required</h2>
          <ul className="mt-3 space-y-2 text-sm text-amber-100/90">{result.advisory.humanReviewRequired.map((item, index) => <li key={`${index}-${item}`} className="flex gap-2"><span>•</span><span>{item}</span></li>)}</ul>
        </section>
      </>}
    </div>
  );
}

function Metric({ label, value, detail, ok }: { label: string; value: string; detail: string; ok: boolean }) {
  return <div className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="flex items-center justify-between text-xs text-gray-500"><span>{label}</span>{ok ? <CheckCircle2 size={14} className="text-emerald-400" /> : <AlertTriangle size={14} className="text-amber-400" />}</div><div className="mt-2 text-xl font-semibold text-white">{value}</div><div className="mt-1 truncate text-[10px] text-gray-600" title={detail}>{detail}</div></div>;
}

function Empty({ text }: { text: string }) {
  return <div className="rounded border border-dashed border-gray-800 p-5 text-center text-xs text-gray-500">{text}</div>;
}
