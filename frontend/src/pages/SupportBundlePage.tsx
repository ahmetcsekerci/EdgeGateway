import { useState } from "react";
import { Archive, CheckCircle2, Database, Download, FileKey2, History, ShieldCheck } from "lucide-react";
import { downloadSupportBundle } from "@/api/supportBundle";

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error);
}

export default function SupportBundlePage() {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  async function generate() {
    try {
      setBusy(true);
      setError("");
      setNotice("");
      const bundle = await downloadSupportBundle();
      const url = URL.createObjectURL(bundle.blob);
      const anchor = document.createElement("a");
      anchor.href = url;
      anchor.download = bundle.fileName;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);
      setNotice(`${bundle.fileName} generated. Review the archive before sharing it outside your support boundary.`);
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-5">
      <header>
        <div className="mb-1 flex items-center gap-2 text-xs font-semibold uppercase tracking-[0.16em] text-cyan-400">
          <Archive size={15} /> Bounded diagnostics export
        </div>
        <h1 className="text-2xl font-semibold text-white">Support Bundle</h1>
        <p className="mt-1 max-w-3xl text-sm text-gray-400">
          Generate a redacted diagnostic archive for troubleshooting without exporting the gateway database, historian values, credentials, or private signing keys.
        </p>
      </header>

      {error && <div className="rounded border border-red-900/60 bg-red-950/30 px-4 py-3 text-sm text-red-300">{error}</div>}
      {notice && <div className="rounded border border-emerald-900/60 bg-emerald-950/20 px-4 py-3 text-sm text-emerald-300">{notice}</div>}

      <section className="grid gap-3 md:grid-cols-2 xl:grid-cols-4">
        <PolicyCard icon={ShieldCheck} title="Redacted configuration" detail="Password, secret, token, API key, cookie, authorization and connection-string keys are removed." />
        <PolicyCard icon={Database} title="No database export" detail="SQLite data and raw historian process values are deliberately excluded." />
        <PolicyCard icon={FileKey2} title="No credential material" detail="User credentials and configuration-package private signing keys are never copied into the archive." />
        <PolicyCard icon={History} title="Bounded logs" detail="At most 2,000 sanitized lines are read, only from the gateway data-root logs directory." />
      </section>

      <section className="rounded-lg border border-gray-800 bg-gray-900/60 p-5">
        <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
          <div>
            <h2 className="text-sm font-semibold text-white">Archive contents</h2>
            <p className="mt-1 text-xs text-gray-500">Build/release metadata, redacted configuration summary, runtime diagnostics, bounded inventory counts, module catalog, support policy and sanitized logs.</p>
          </div>
          <button type="button" disabled={busy} onClick={() => void generate()} className="flex shrink-0 items-center justify-center gap-2 rounded bg-cyan-700 px-4 py-2.5 text-sm font-medium text-white hover:bg-cyan-600 disabled:cursor-not-allowed disabled:opacity-50">
            <Download size={16} /> {busy ? "Generating…" : "Generate & download ZIP"}
          </button>
        </div>
      </section>

      <div className="rounded border border-amber-800/50 bg-amber-950/20 p-3 text-sm text-amber-200">
        A support bundle is safer than a raw backup, but it can still contain infrastructure names, topology and diagnostic metadata. Treat it as internal operational information and review it before external sharing.
      </div>
    </div>
  );
}

function PolicyCard({ icon: Icon, title, detail }: { icon: typeof ShieldCheck; title: string; detail: string }) {
  return <div className="rounded-lg border border-gray-800 bg-gray-900/60 p-4"><div className="flex items-center gap-2 text-sm font-medium text-gray-200"><CheckCircle2 size={14} className="text-emerald-400" /><Icon size={15} className="text-cyan-400" /> {title}</div><p className="mt-2 text-xs leading-5 text-gray-500">{detail}</p></div>;
}
