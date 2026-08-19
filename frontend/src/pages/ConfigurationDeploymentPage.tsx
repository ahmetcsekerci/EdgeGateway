import { useCallback, useEffect, useMemo, useState } from "react";
import { AlertTriangle, CheckCircle2, FileCheck2, Loader2, RefreshCw, ShieldCheck, Upload } from "lucide-react";
import {
  createConfigurationApplyPlan,
  getConfigurationApplyPlan,
  getConfigurationPackageTrust,
  listStagedConfigurationPackages,
  preflightConfigurationPackage,
  stageConfigurationPackage,
  type ConfigurationApplyPlan,
  type ConfigurationPackage,
  type ConfigurationPackagePreflightReport,
  type ConfigurationPackageTrustInfo,
  type StagedConfigurationPackageInfo,
} from "@/api/configurationPackages";

function shortHash(value: string): string {
  return value.length > 20 ? `${value.slice(0, 12)}…${value.slice(-6)}` : value;
}

export default function ConfigurationDeploymentPage() {
  const [trust, setTrust] = useState<ConfigurationPackageTrustInfo | null>(null);
  const [staged, setStaged] = useState<StagedConfigurationPackageInfo[]>([]);
  const [plan, setPlan] = useState<ConfigurationApplyPlan | null>(null);
  const [selectedPackageId, setSelectedPackageId] = useState("");
  const [reason, setReason] = useState("");
  const [preflight, setPreflight] = useState<ConfigurationPackagePreflightReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    try {
      setBusy(true);
      setError("");
      const [trustInfo, stagedPackages, currentPlan] = await Promise.all([
        getConfigurationPackageTrust(),
        listStagedConfigurationPackages(),
        getConfigurationApplyPlan(),
      ]);
      setTrust(trustInfo);
      setStaged(stagedPackages);
      setPlan(currentPlan);
      setSelectedPackageId((current) => current || stagedPackages[0]?.packageId || "");
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const selected = useMemo(
    () => staged.find((item) => item.packageId === selectedPackageId) ?? null,
    [staged, selectedPackageId],
  );

  const importPackage = async (file: File | null) => {
    if (!file) return;
    try {
      setBusy(true);
      setError("");
      setPreflight(null);
      const text = await file.text();
      const pkg = JSON.parse(text) as ConfigurationPackage;
      const report = await preflightConfigurationPackage(pkg);
      setPreflight(report);
      if (!report.accepted) return;
      const result = await stageConfigurationPackage(pkg);
      if (!result.staged) {
        setError(result.preflight.errors.join(" ") || "Package was not staged.");
        return;
      }
      setSelectedPackageId(result.packageId);
      await load();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Package import failed.");
    } finally {
      setBusy(false);
    }
  };

  const createPlan = async () => {
    if (!selectedPackageId) return;
    try {
      setBusy(true);
      setError("");
      setPlan(await createConfigurationApplyPlan(selectedPackageId, reason));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Apply planning failed.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      <header className="flex flex-col gap-3 xl:flex-row xl:items-end xl:justify-between">
        <div>
          <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-cyan-400">
            <ShieldCheck size={15} /> Signed site configuration
          </div>
          <h1 className="text-2xl font-semibold text-white">Configuration Deployment</h1>
          <p className="mt-1 max-w-3xl text-sm text-gray-400">
            Import, verify and stage portable site configuration, then generate an immutable change plan. This phase does not modify live configuration.
          </p>
        </div>
        <button
          type="button"
          onClick={() => void load()}
          disabled={busy}
          className="inline-flex items-center gap-2 rounded border border-gray-700 px-3 py-2 text-sm text-gray-300 hover:bg-gray-800 disabled:opacity-50"
        >
          <RefreshCw size={15} className={busy ? "animate-spin" : ""} /> Refresh
        </button>
      </header>

      {error && (
        <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>
      )}

      <section className="grid gap-4 xl:grid-cols-2">
        <div className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-3 flex items-center gap-2 text-sm font-semibold text-white"><ShieldCheck size={16} className="text-emerald-300" /> Trust identity</div>
          <div className="space-y-2 text-xs text-gray-400">
            <div className="flex justify-between gap-4"><span>Algorithm</span><span className="font-mono text-gray-200">{trust?.algorithm ?? "—"}</span></div>
            <div className="flex justify-between gap-4"><span>Signing key fingerprint</span><span className="max-w-[70%] truncate font-mono text-cyan-300" title={trust?.signingKeyFingerprintSha256}>{trust ? shortHash(trust.signingKeyFingerprintSha256) : "—"}</span></div>
          </div>
        </div>

        <div className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
          <div className="mb-3 flex items-center gap-2 text-sm font-semibold text-white"><Upload size={16} className="text-cyan-300" /> Import signed package</div>
          <label className="flex cursor-pointer items-center justify-center rounded border border-dashed border-gray-700 bg-gray-950/50 px-4 py-6 text-center text-sm text-gray-400 hover:border-cyan-800 hover:text-gray-200">
            <input
              type="file"
              accept=".json,.edgecfg"
              className="hidden"
              disabled={busy}
              onChange={(event) => void importPackage(event.target.files?.[0] ?? null)}
            />
            {busy ? <Loader2 size={18} className="mr-2 animate-spin" /> : <FileCheck2 size={18} className="mr-2" />}
            Select package JSON → preflight → stage
          </label>
          {preflight && (
            <div className={`mt-3 rounded border px-3 py-2 text-xs ${preflight.accepted ? "border-emerald-800/60 bg-emerald-950/20 text-emerald-300" : "border-red-800/60 bg-red-950/20 text-red-300"}`}>
              <div className="flex items-center gap-2 font-medium">
                {preflight.accepted ? <CheckCircle2 size={14} /> : <AlertTriangle size={14} />}
                {preflight.accepted ? "Preflight accepted" : "Preflight rejected"}
              </div>
              {preflight.errors.map((item) => <div key={item} className="mt-1">{item}</div>)}
              {preflight.warnings.map((item) => <div key={item} className="mt-1 text-amber-300">Warning: {item}</div>)}
            </div>
          )}
        </div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60">
        <div className="border-b border-gray-800 px-4 py-3">
          <h2 className="text-sm font-semibold text-white">Staged packages</h2>
          <p className="mt-0.5 text-xs text-gray-500">Only packages that already passed signature, target, schema, secret and SCADA preflight are eligible for planning.</p>
        </div>
        <div className="divide-y divide-gray-800">
          {staged.length === 0 ? (
            <div className="px-4 py-8 text-center text-sm text-gray-500">No staged configuration packages.</div>
          ) : staged.map((item) => (
            <label key={item.packageId} className={`flex cursor-pointer flex-col gap-2 px-4 py-3 hover:bg-gray-800/30 sm:flex-row sm:items-center sm:justify-between ${selectedPackageId === item.packageId ? "bg-cyan-950/10" : ""}`}>
              <div className="flex min-w-0 items-start gap-3">
                <input
                  type="radio"
                  name="configuration-package"
                  checked={selectedPackageId === item.packageId}
                  onChange={() => setSelectedPackageId(item.packageId)}
                  className="mt-1"
                />
                <div className="min-w-0">
                  <div className="truncate font-mono text-xs text-gray-200">{item.packageId}</div>
                  <div className="mt-1 text-[10px] text-gray-500">v{item.version} · target {item.targetGatewayId}/{item.targetSiteId}</div>
                </div>
              </div>
              <div className="font-mono text-[10px] text-cyan-300" title={item.sha256}>{shortHash(item.sha256)}</div>
            </label>
          ))}
        </div>
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-4">
        <div className="grid gap-4 lg:grid-cols-[1fr_auto] lg:items-end">
          <div>
            <label className="mb-1 block text-xs font-medium text-gray-400">Deployment reason / change ticket</label>
            <input
              value={reason}
              onChange={(event) => setReason(event.target.value)}
              maxLength={500}
              placeholder="e.g. CHG-2026-0042 — replace legacy pump station configuration"
              className="w-full rounded border border-gray-700 bg-gray-950 px-3 py-2 text-sm text-gray-200 outline-none focus:border-cyan-700"
            />
          </div>
          <button
            type="button"
            onClick={() => void createPlan()}
            disabled={busy || !selected}
            className="inline-flex items-center justify-center gap-2 rounded bg-cyan-700 px-4 py-2 text-sm font-medium text-white hover:bg-cyan-600 disabled:opacity-40"
          >
            {busy ? <Loader2 size={15} className="animate-spin" /> : <FileCheck2 size={15} />}
            Generate Apply Plan
          </button>
        </div>
      </section>

      {plan && (
        <section className="space-y-4 rounded-lg border border-cyan-900/60 bg-cyan-950/10 p-4">
          <div className="flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
            <div>
              <div className="text-xs font-semibold uppercase tracking-wide text-cyan-300">Immutable apply plan</div>
              <div className="mt-1 font-mono text-sm text-white">{plan.packageId} · {plan.state}</div>
              <div className="mt-1 text-xs text-gray-400">{plan.totalChanges} logical changes · created by {plan.actor} · restart required</div>
            </div>
            <div className="text-right font-mono text-[10px] text-gray-500">
              <div title={plan.planId}>plan {shortHash(plan.planId)}</div>
              <div title={plan.packageSha256}>target {shortHash(plan.packageSha256)}</div>
              <div title={plan.currentConfigurationSha256}>current {shortHash(plan.currentConfigurationSha256)}</div>
            </div>
          </div>

          {plan.preflightWarnings.length > 0 && (
            <div className="rounded border border-amber-800/50 bg-amber-950/20 px-3 py-2 text-xs text-amber-200">
              {plan.preflightWarnings.map((warning) => <div key={warning}>• {warning}</div>)}
            </div>
          )}

          <div className="overflow-x-auto rounded border border-gray-800">
            <table className="min-w-full text-left text-xs">
              <thead className="bg-gray-950/60 text-[10px] uppercase tracking-wide text-gray-500">
                <tr><th className="px-3 py-2">Domain</th><th className="px-3 py-2">Added</th><th className="px-3 py-2">Removed</th><th className="px-3 py-2">Changed</th><th className="px-3 py-2">IDs</th></tr>
              </thead>
              <tbody>
                {plan.domains.map((domain) => (
                  <tr key={domain.domain} className="border-t border-gray-800 text-gray-300">
                    <td className="px-3 py-2 font-medium text-gray-200">{domain.domain}</td>
                    <td className="px-3 py-2 text-emerald-300">{domain.addedCount}</td>
                    <td className="px-3 py-2 text-red-300">{domain.removedCount}</td>
                    <td className="px-3 py-2 text-amber-300">{domain.changedCount}</td>
                    <td className="max-w-xl px-3 py-2 font-mono text-[10px] text-gray-500">
                      {[...domain.addedIds.map((id) => `+${id}`), ...domain.removedIds.map((id) => `-${id}`), ...domain.changedIds.map((id) => `~${id}`)].join(", ") || "—"}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div className="flex items-start gap-2 rounded border border-blue-900/60 bg-blue-950/20 px-3 py-2 text-xs text-blue-200">
            <ShieldCheck size={14} className="mt-0.5 shrink-0" />
            R3A is planning-only. Live repositories and runtime configuration have not been modified. Activation becomes available only after the restart-bound R3B candidate workflow is prepared.
          </div>
        </section>
      )}
    </div>
  );
}
