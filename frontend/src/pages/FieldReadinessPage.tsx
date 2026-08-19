import { useCallback, useEffect, useMemo, useState } from "react";
import { AlertTriangle, CheckCircle2, HardDrive, KeyRound, RefreshCw, RotateCcw, ShieldCheck, Trash2 } from "lucide-react";
import {
  analyzeRetirement,
  executeRetirement,
  getFieldHardening,
  getFieldSecurity,
  getRetirementHistory,
  recordRecoveryDrill,
  rejectOpcUaCertificate,
  removeConfigurationKey,
  trustConfigurationKey,
  trustOpcUaCertificate,
  type ConfigurationRetirementRecord,
  type FieldHardeningSnapshot,
  type FieldSecuritySnapshot,
  type ManualRetirementAnalysis,
} from "@/api/fieldReadiness";

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

function short(value: string): string {
  return value.length > 24 ? `${value.slice(0, 12)}…${value.slice(-8)}` : value;
}

export default function FieldReadinessPage() {
  const [hardening, setHardening] = useState<FieldHardeningSnapshot | null>(null);
  const [security, setSecurity] = useState<FieldSecuritySnapshot | null>(null);
  const [history, setHistory] = useState<ConfigurationRetirementRecord[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  const [keyLabel, setKeyLabel] = useState("");
  const [keyPem, setKeyPem] = useState("");
  const [retirementDomain, setRetirementDomain] = useState("tags");
  const [retirementIdentity, setRetirementIdentity] = useState("");
  const [retirementReason, setRetirementReason] = useState("");
  const [retirementReplacement, setRetirementReplacement] = useState("");
  const [analysis, setAnalysis] = useState<ManualRetirementAnalysis | null>(null);
  const [drillBackup, setDrillBackup] = useState("");
  const [drillRto, setDrillRto] = useState("300");
  const [drillVerified, setDrillVerified] = useState(false);
  const [drillNote, setDrillNote] = useState("");

  const load = useCallback(async () => {
    setBusy(true);
    setError("");
    try {
      const [nextHardening, nextSecurity, nextHistory] = await Promise.all([
        getFieldHardening(),
        getFieldSecurity(),
        getRetirementHistory(),
      ]);
      setHardening(nextHardening);
      setSecurity(nextSecurity);
      setHistory(nextHistory);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const overallReady = Boolean(hardening?.ready && security?.ready);
  const blockers = useMemo(() => hardening?.blockers ?? [], [hardening]);
  const warnings = useMemo(() => hardening?.warnings ?? [], [hardening]);

  const mutate = async (action: () => Promise<unknown>, message: string) => {
    setBusy(true);
    setError("");
    setNotice("");
    try {
      await action();
      setNotice(message);
      await load();
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  const runAnalysis = async () => {
    setBusy(true);
    setError("");
    setNotice("");
    try {
      setAnalysis(await analyzeRetirement(retirementDomain, retirementIdentity));
    } catch (err) {
      setError(errorText(err));
      setAnalysis(null);
    } finally {
      setBusy(false);
    }
  };

  const retire = async () => {
    if (!analysis || !analysis.canRetireImmediately) return;
    if (!window.confirm(`Retire ${analysis.domain}/${analysis.identity}?\n\nThis disables the active identity but preserves historical references.`)) return;
    await mutate(() => executeRetirement({
      domain: analysis.domain,
      identity: analysis.identity,
      analysisToken: analysis.analysisToken,
      reason: retirementReason,
      replacementId: retirementReplacement || null,
    }), `Retired ${analysis.domain}/${analysis.identity}.`);
    setAnalysis(null);
    setRetirementIdentity("");
    setRetirementReason("");
    setRetirementReplacement("");
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold text-white">Field Readiness</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Operational release gate for brownfield deployments: persistence, storage, adapter health, recovery evidence,
            certificate trust and controlled retirement. This page never injects faults or issues PLC control commands.
          </p>
        </div>
        <button onClick={() => void load()} disabled={busy} className="inline-flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-200 hover:bg-gray-800 disabled:opacity-50">
          <RefreshCw size={16} className={busy ? "animate-spin" : ""} /> Refresh
        </button>
      </div>

      {error && <div className="rounded border border-red-800 bg-red-950/40 p-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-800 bg-emerald-950/30 p-3 text-sm text-emerald-300">{notice}</div>}

      <section className={`rounded-lg border p-5 ${overallReady ? "border-emerald-800 bg-emerald-950/20" : "border-amber-800 bg-amber-950/20"}`}>
        <div className="flex items-center gap-3">
          {overallReady ? <CheckCircle2 className="text-emerald-400" /> : <AlertTriangle className="text-amber-400" />}
          <div>
            <h2 className="font-semibold text-white">{overallReady ? "Field gate is clear" : "Field gate has open items"}</h2>
            <p className="text-sm text-gray-400">A clear snapshot is necessary evidence, not a substitute for FAT/SAT or the Cutover approval workflow.</p>
          </div>
        </div>
        {(blockers.length > 0 || warnings.length > 0) && (
          <div className="mt-4 grid gap-3 lg:grid-cols-2">
            <div>
              <div className="mb-2 text-xs font-semibold uppercase tracking-wide text-red-300">Blockers</div>
              <div className="space-y-1 text-sm text-red-200">{blockers.length ? blockers.map((x) => <div key={x}>• {x}</div>) : <div className="text-gray-500">None</div>}</div>
            </div>
            <div>
              <div className="mb-2 text-xs font-semibold uppercase tracking-wide text-amber-300">Warnings</div>
              <div className="space-y-1 text-sm text-amber-200">{warnings.length ? warnings.map((x) => <div key={x}>• {x}</div>) : <div className="text-gray-500">None</div>}</div>
            </div>
          </div>
        )}
      </section>

      <div className="grid gap-4 lg:grid-cols-4">
        <Metric title="SQLite" value={hardening?.databaseHealthy ? "Healthy" : "Blocked"} detail={hardening?.databaseDetail ?? "Loading…"} />
        <Metric title="Disk free" value={hardening ? `${hardening.diskFreePercent.toFixed(1)}%` : "—"} detail={hardening ? `${(hardening.diskFreeBytes / 1024 / 1024 / 1024).toFixed(1)} GiB` : ""} />
        <Metric title="Clock discontinuity" value={hardening ? `${hardening.maximumClockDiscontinuitySeconds.toFixed(3)} s` : "—"} detail={hardening?.previousShutdownUnclean ? "Previous shutdown was unclean" : "No unclean-shutdown evidence"} />
        <Metric title="Recovery" value={hardening?.latestRecoveryDrill?.restoreVerified ? "Drill verified" : "Evidence needed"} detail={hardening?.latestVerifiedBackup ?? "No verified backup"} />
      </div>

      <section className="rounded-lg border border-gray-800 bg-gray-950/40 p-5">
        <div className="mb-4 flex items-center gap-2"><HardDrive size={18} className="text-sky-400" /><h2 className="font-semibold text-white">Runtime & adapter health</h2></div>
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead className="text-xs uppercase text-gray-500"><tr><th className="pb-2">Instance</th><th>Protocol</th><th>Health</th><th>Reads</th><th>Failures</th><th>Last good read</th></tr></thead>
            <tbody className="divide-y divide-gray-800">
              {(hardening?.adapters ?? []).map((adapter) => (
                <tr key={adapter.instanceName} className="text-gray-300">
                  <td className="py-2 font-medium text-white">{adapter.instanceName}</td><td>{adapter.adapterType}</td>
                  <td className={adapter.health === "Healthy" ? "text-emerald-300" : "text-amber-300"}>{adapter.health}</td>
                  <td>{adapter.successfulReadCount}</td><td>{adapter.failedReadCount}</td><td>{adapter.lastSuccessfulRead ? new Date(adapter.lastSuccessfulRead).toLocaleString() : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-950/40 p-5">
        <div className="mb-4 flex items-center gap-2"><ShieldCheck size={18} className="text-emerald-400" /><h2 className="font-semibold text-white">OPC UA certificate trust</h2></div>
        <div className="space-y-2">
          {(security?.opcUaCertificates ?? []).map((cert) => (
            <div key={`${cert.store}-${cert.fingerprintSha256}`} className="flex flex-wrap items-center justify-between gap-3 rounded border border-gray-800 p-3 text-sm">
              <div className="min-w-0">
                <div className="font-medium text-white">{cert.subject || "Unnamed certificate"}</div>
                <div className="mt-1 text-xs text-gray-500">{cert.store} · {short(cert.fingerprintSha256)} · expires {new Date(cert.notAfterUtc).toLocaleDateString()} ({cert.expiryStatus})</div>
              </div>
              <div className="flex gap-2">
                {cert.store === "rejected" && <button disabled={busy || cert.expiryStatus === "Expired"} onClick={() => void mutate(() => trustOpcUaCertificate(cert.fingerprintSha256), "OPC UA certificate trusted.")} className="rounded border border-emerald-700 px-3 py-1.5 text-xs text-emerald-300 hover:bg-emerald-950/40 disabled:opacity-40">Trust</button>}
                {cert.store === "trusted" && <button disabled={busy} onClick={() => void mutate(() => rejectOpcUaCertificate(cert.fingerprintSha256), "OPC UA certificate removed from trust.")} className="rounded border border-red-800 px-3 py-1.5 text-xs text-red-300 hover:bg-red-950/40 disabled:opacity-40">Reject</button>}
              </div>
            </div>
          ))}
          {(security?.opcUaCertificates.length ?? 0) === 0 && <p className="text-sm text-gray-500">No OPC UA certificate artifacts found yet.</p>}
        </div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-950/40 p-5">
        <div className="mb-4 flex items-center gap-2"><KeyRound size={18} className="text-violet-400" /><h2 className="font-semibold text-white">Configuration-package trust</h2></div>
        <div className="space-y-2">
          {(security?.configurationPackageTrustedKeys ?? []).map((key) => (
            <div key={key.fingerprintSha256} className="flex flex-wrap items-center justify-between gap-3 rounded border border-gray-800 p-3 text-sm">
              <div><div className="font-medium text-white">{key.label}</div><div className="text-xs text-gray-500">{key.source} · RSA {key.keySize} · {short(key.fingerprintSha256)}</div></div>
              {key.removable && <button disabled={busy} onClick={() => void mutate(() => removeConfigurationKey(key.fingerprintSha256), "Package trust key removed.")} className="inline-flex items-center gap-1 rounded border border-red-800 px-2 py-1.5 text-xs text-red-300"><Trash2 size={13} /> Remove</button>}
            </div>
          ))}
        </div>
        <div className="mt-4 grid gap-3 lg:grid-cols-[220px_1fr_auto]">
          <input value={keyLabel} onChange={(e) => setKeyLabel(e.target.value)} placeholder="Key label" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white" />
          <textarea value={keyPem} onChange={(e) => setKeyPem(e.target.value)} placeholder="-----BEGIN PUBLIC KEY-----" rows={3} className="rounded border border-gray-700 bg-gray-900 px-3 py-2 font-mono text-xs text-white" />
          <button disabled={busy || !keyPem.trim()} onClick={() => void mutate(async () => { await trustConfigurationKey(keyPem, keyLabel); setKeyPem(""); setKeyLabel(""); }, "Package trust key added.")} className="self-end rounded bg-industrial-600 px-4 py-2 text-sm text-white disabled:opacity-40">Add trusted key</button>
        </div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-950/40 p-5">
        <div className="mb-4 flex items-center gap-2"><RotateCcw size={18} className="text-amber-400" /><h2 className="font-semibold text-white">Recovery drill evidence</h2></div>
        <div className="grid gap-3 lg:grid-cols-4">
          <input value={drillBackup} onChange={(e) => setDrillBackup(e.target.value)} placeholder="edgegateway_YYYYMMDD_....db" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white" />
          <input value={drillRto} onChange={(e) => setDrillRto(e.target.value)} type="number" min={1} max={86400} placeholder="Observed RTO seconds" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white" />
          <input value={drillNote} onChange={(e) => setDrillNote(e.target.value)} placeholder="What was restored and verified?" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white" />
          <label className="flex items-center gap-2 text-sm text-gray-300"><input type="checkbox" checked={drillVerified} onChange={(e) => setDrillVerified(e.target.checked)} /> Restore verified</label>
        </div>
        <button disabled={busy || !drillBackup || !drillNote} onClick={() => void mutate(() => recordRecoveryDrill({ backupFile: drillBackup, observedRtoSeconds: Number(drillRto), restoreVerified: drillVerified, note: drillNote }), "Recovery drill evidence recorded.")} className="mt-3 rounded border border-amber-700 px-4 py-2 text-sm text-amber-200 disabled:opacity-40">Record verified drill evidence</button>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-950/40 p-5">
        <h2 className="font-semibold text-white">Manual retirement impact review</h2>
        <p className="mt-1 text-sm text-gray-400">Direct live retirement is intentionally limited to identities with native safe deactivation. Structural and SCADA identities are redirected to signed restart-bound deployment.</p>
        <div className="mt-4 grid gap-3 lg:grid-cols-[220px_1fr_auto]">
          <select value={retirementDomain} onChange={(e) => { setRetirementDomain(e.target.value); setAnalysis(null); }} className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white">
            <option value="connections">Connection</option><option value="tags">Tag</option><option value="dataRoutes">Data route</option><option value="alarmRules">Alarm rule</option>
            <option value="sites">Site</option><option value="assets">Asset</option><option value="devices">Device</option><option value="assetTemplates">Asset template</option>
            <option value="scadaScreens">SCADA screen</option><option value="scadaTemplates">SCADA template</option><option value="layouts">Layout</option>
          </select>
          <input value={retirementIdentity} onChange={(e) => { setRetirementIdentity(e.target.value); setAnalysis(null); }} placeholder="Exact identity" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-sm text-white" />
          <button disabled={busy || !retirementIdentity.trim()} onClick={() => void runAnalysis()} className="rounded border border-sky-700 px-4 py-2 text-sm text-sky-200 disabled:opacity-40">Analyze impact</button>
        </div>
        {analysis && (
          <div className="mt-4 rounded border border-gray-800 p-4 text-sm">
            <div className="flex flex-wrap items-center gap-3"><span className="font-medium text-white">{analysis.domain}/{analysis.identity}</span><span className={analysis.canRetireImmediately ? "text-emerald-300" : "text-amber-300"}>{analysis.canRetireImmediately ? "Direct retirement permitted" : analysis.requiresSignedDeployment ? "Signed deployment required" : "Blocked"}</span></div>
            <div className="mt-3 space-y-1">{analysis.dependencies.map((dep) => <div key={`${dep.kind}-${dep.identity}`} className={dep.blocking ? "text-red-300" : "text-gray-300"}>• {dep.kind}:{dep.identity} — {dep.detail}</div>)}</div>
            {analysis.warnings.map((warning) => <div key={warning} className="mt-2 text-amber-300">• {warning}</div>)}
            {analysis.canRetireImmediately && <div className="mt-4 grid gap-3 lg:grid-cols-[1fr_260px_auto]"><input value={retirementReason} onChange={(e) => setRetirementReason(e.target.value)} placeholder="Retirement reason" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-white" /><input value={retirementReplacement} onChange={(e) => setRetirementReplacement(e.target.value)} placeholder="Replacement ID (optional)" className="rounded border border-gray-700 bg-gray-900 px-3 py-2 text-white" /><button disabled={busy || retirementReason.trim().length < 5} onClick={() => void retire()} className="rounded border border-red-800 px-4 py-2 text-red-300 disabled:opacity-40">Retire identity</button></div>}
          </div>
        )}
        <div className="mt-5 border-t border-gray-800 pt-4"><div className="mb-2 text-xs font-semibold uppercase tracking-wide text-gray-500">Recent retirement history</div><div className="space-y-1 text-xs text-gray-400">{history.slice(0, 10).map((item) => <div key={`${item.domain}-${item.identity}`}>{new Date(item.retiredAtUtc).toLocaleString()} · {item.domain}/{item.identity} · {item.retiredBy} · {item.reason}</div>)}</div></div>
      </section>
    </div>
  );
}

function Metric({ title, value, detail }: { title: string; value: string; detail: string }) {
  return <div className="rounded-lg border border-gray-800 bg-gray-950/40 p-4"><div className="text-xs uppercase tracking-wide text-gray-500">{title}</div><div className="mt-2 text-lg font-semibold text-white">{value}</div><div className="mt-1 text-xs text-gray-500">{detail}</div></div>;
}
