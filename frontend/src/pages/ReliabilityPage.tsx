import { useCallback, useEffect, useMemo, useState } from "react";
import { AlertTriangle, CheckCircle2, Clock3, RefreshCw, ShieldCheck, TimerReset } from "lucide-react";
import { getReliability, type ReliabilityReport } from "@/api/reliability";

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

function minutes(value: number | null | undefined): string {
  if (value == null || !Number.isFinite(value)) return "—";
  if (value < 120) return `${value.toFixed(1)} min`;
  return `${(value / 60).toFixed(1)} h`;
}

function coverageText(used: number, eligible: number): string {
  if (eligible === 0) return "No incidents in range";
  return `${used}/${eligible} incidents with usable resolution data`;
}

export default function ReliabilityPage() {
  const [days, setDays] = useState(30);
  const [assetId, setAssetId] = useState("");
  const [report, setReport] = useState<ReliabilityReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    try {
      setLoading(true);
      setError("");
      const to = new Date();
      const from = new Date(to.getTime() - days * 24 * 60 * 60 * 1000);
      setReport(await getReliability({
        from: from.toISOString(),
        to: to.toISOString(),
        assetId: assetId.trim() || undefined,
      }));
    } catch (err) {
      setError(errorText(err));
    } finally {
      setLoading(false);
    }
  }, [assetId, days]);

  useEffect(() => { void load(); }, [load]);

  const rootCauses = useMemo(
    () => Object.entries(report?.rootCauses ?? {}).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0])),
    [report],
  );

  return (
    <div className="space-y-5">
      <header className="flex flex-col gap-3 lg:flex-row lg:items-end lg:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-industrial-400">
            <ShieldCheck size={15} /> Explainable reliability
          </div>
          <h1 className="text-2xl font-semibold text-white">Reliability</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Incident-derived MTTR, downtime and failure concentration. Metrics are shown only when persisted incident data supports them; missing coverage is reported instead of estimated.
          </p>
        </div>
        <button type="button" onClick={() => void load()} disabled={loading} className="flex items-center gap-2 self-start rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800 disabled:opacity-50">
          <RefreshCw size={15} className={loading ? "animate-spin" : ""} /> Refresh
        </button>
      </header>

      <section className="flex flex-col gap-3 rounded-lg border border-gray-800 bg-gray-900/60 p-4 md:flex-row md:items-end">
        <div>
          <div className="mb-1 text-xs text-gray-500">Window</div>
          <div className="flex gap-1">
            {[7, 30, 90].map((value) => <button key={value} type="button" onClick={() => setDays(value)} className={`rounded px-3 py-2 text-xs ${days === value ? "bg-industrial-600 text-white" : "border border-gray-700 text-gray-400 hover:bg-gray-800"}`}>{value} days</button>)}
          </div>
        </div>
        <label className="min-w-0 flex-1 text-xs text-gray-500">Asset ID filter
          <input className="input mt-1 w-full" value={assetId} onChange={(event) => setAssetId(event.target.value)} placeholder="Optional exact asset ID" />
        </label>
      </section>

      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {loading && !report && <div className="rounded border border-gray-800 p-8 text-center text-sm text-gray-500">Loading reliability data…</div>}

      {report && <>
        <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
          <MetricCard icon={Clock3} label="MTTR" value={minutes(report.mttr.value)} detail={coverageText(report.mttr.coverage.usedRecords, report.mttr.coverage.eligibleRecords)} healthy={report.mttr.value != null} />
          <MetricCard icon={TimerReset} label="Recorded downtime" value={minutes(report.downtimeMinutes)} detail="Sum of valid incident resolution intervals" healthy={report.resolvedIncidentCount > 0} />
          <MetricCard icon={AlertTriangle} label="Open incidents" value={String(report.openIncidentCount)} detail={`${report.incidentCount} total incidents in window`} healthy={report.openIncidentCount === 0} />
          <MetricCard icon={CheckCircle2} label="Resolved incidents" value={String(report.resolvedIncidentCount)} detail={`${report.mttr.coverage.usedRecords} usable for MTTR`} healthy={report.resolvedIncidentCount > 0} />
        </div>

        {report.incidentCount === 0 && <div className="rounded border border-dashed border-gray-700 bg-gray-950/30 p-8 text-center">
          <div className="text-sm font-medium text-gray-300">No incidents in this window</div>
          <p className="mt-1 text-xs text-gray-500">No reliability rate is inferred from an empty incident history. Expand the time range or remove the asset filter.</p>
        </div>}

        <div className="grid gap-5 xl:grid-cols-2">
          <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
            <h2 className="text-sm font-semibold text-white">Downtime Pareto</h2>
            <p className="mt-1 text-xs text-gray-500">Resolved incidents grouped by recorded downtime category.</p>
            <div className="mt-3 space-y-2">
              {report.downtimePareto.length === 0 && <Empty text="No categorized resolved incidents in range." />}
              {report.downtimePareto.map((item) => {
                const max = Math.max(...report.downtimePareto.map((candidate) => candidate.downtimeMinutes), 1);
                const width = Math.max(4, (item.downtimeMinutes / max) * 100);
                return <div key={item.category} className="rounded border border-gray-800 bg-gray-950/50 p-3">
                  <div className="flex items-center justify-between gap-3 text-xs"><span className="truncate font-medium text-gray-200">{item.category}</span><span className="shrink-0 text-gray-400">{minutes(item.downtimeMinutes)} · {item.incidentCount}</span></div>
                  <div className="mt-2 h-1.5 overflow-hidden rounded bg-gray-800"><div className="h-full rounded bg-industrial-500" style={{ width: `${width}%` }} /></div>
                </div>;
              })}
            </div>
          </section>

          <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
            <h2 className="text-sm font-semibold text-white">Root causes</h2>
            <p className="mt-1 text-xs text-gray-500">Only diagnosed, resolved incidents are counted.</p>
            <div className="mt-3 overflow-hidden rounded border border-gray-800">
              {rootCauses.length === 0 && <Empty text="No diagnosed root causes in range." />}
              {rootCauses.map(([cause, count]) => <div key={cause} className="flex items-center justify-between border-b border-gray-800 px-3 py-2 text-xs last:border-b-0"><span className="text-gray-300">{cause}</span><span className="rounded bg-gray-800 px-2 py-0.5 font-mono text-gray-400">{count}</span></div>)}
            </div>
          </section>
        </div>

        <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-3"><h2 className="text-sm font-semibold text-white">Asset reliability summary</h2><p className="mt-1 text-xs text-gray-500">Status is descriptive: Attention = unresolved incident exists; Stable = only resolved incidents; Insufficient data = no valid resolution duration.</p></div>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[820px] text-left text-xs">
              <thead className="border-b border-gray-800 text-gray-500"><tr><th className="px-2 py-2">Asset</th><th className="px-2 py-2">Status</th><th className="px-2 py-2">Incidents</th><th className="px-2 py-2">Open</th><th className="px-2 py-2">Resolved</th><th className="px-2 py-2">Downtime</th><th className="px-2 py-2">MTTR</th><th className="px-2 py-2">Latest incident</th></tr></thead>
              <tbody>{report.assets.map((asset) => <tr key={asset.assetId} className="border-b border-gray-800/70"><td className="px-2 py-2 font-mono text-gray-300">{asset.assetId}</td><td className="px-2 py-2"><Status value={asset.status} /></td><td className="px-2 py-2">{asset.incidentCount}</td><td className="px-2 py-2">{asset.openIncidentCount}</td><td className="px-2 py-2">{asset.resolvedIncidentCount}</td><td className="px-2 py-2">{minutes(asset.downtimeMinutes)}</td><td className="px-2 py-2" title={asset.mttrCoverage.missingReason ?? undefined}>{minutes(asset.mttrMinutes)}</td><td className="px-2 py-2 text-gray-500">{asset.latestIncidentAt ? new Date(asset.latestIncidentAt).toLocaleString() : "—"}</td></tr>)}</tbody>
            </table>
            {report.assets.length === 0 && <Empty text="No asset-linked incidents in range." />}
          </div>
        </section>

        <div className="rounded border border-sky-900/50 bg-sky-950/20 p-3 text-xs text-sky-200">
          This view intentionally does not claim MTBF or true equipment availability yet. Those require trustworthy operating-time and failure-boundary data, not only incident timestamps.
        </div>
      </>}
    </div>
  );
}

function MetricCard({ icon: Icon, label, value, detail, healthy }: { icon: typeof Clock3; label: string; value: string; detail: string; healthy: boolean }) {
  return <div className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="flex items-center justify-between text-xs text-gray-500"><span>{label}</span><Icon size={15} className={healthy ? "text-emerald-400" : "text-amber-400"} /></div><div className="mt-2 text-xl font-semibold text-white">{value}</div><div className="mt-1 text-[10px] text-gray-600">{detail}</div></div>;
}

function Status({ value }: { value: string }) {
  const classes = value === "Attention" ? "border-amber-800 bg-amber-950/40 text-amber-300" : value === "Stable" ? "border-emerald-800 bg-emerald-950/30 text-emerald-300" : "border-gray-700 bg-gray-900 text-gray-400";
  return <span className={`inline-flex rounded border px-2 py-0.5 text-[10px] ${classes}`}>{value}</span>;
}

function Empty({ text }: { text: string }) {
  return <div className="p-5 text-center text-xs text-gray-500">{text}</div>;
}
