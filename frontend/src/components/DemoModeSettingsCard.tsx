import { useEffect, useState } from "react";
import { Clock, Loader2 } from "lucide-react";
import { getDemoMode, updateDemoMode } from "@/api/demoMode";

export default function DemoModeSettingsCard() {
  const [enabled, setEnabled] = useState<boolean | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState("");
  const [reload, setReload] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setError(null);
    void getDemoMode(controller.signal).then((settings) => {
      if (!controller.signal.aborted) setEnabled(settings.enabled);
    }).catch((cause: unknown) => {
      if (!controller.signal.aborted)
        setError(cause instanceof Error ? cause.message : "Could not load demo mode.");
    });
    return () => controller.abort();
  }, [reload]);

  const toggle = async () => {
    if (enabled === null || saving) return;
    setSaving(true);
    setError(null);
    setFeedback("");
    try {
      const saved = await updateDemoMode(!enabled);
      setEnabled(saved.enabled);
      setFeedback(saved.enabled ? "Demo mode enabled. History cleanup has been requested." : "Demo mode disabled. The 48-hour cleanup has stopped.");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Could not save demo mode.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <section aria-labelledby="demo-mode-title" className="rounded-lg border border-gray-800 bg-gray-950/60 px-5 py-4">
      <div className="flex items-center justify-between gap-4">
        <div className="flex items-center gap-3">
          <Clock className="h-5 w-5 shrink-0 text-industrial-500" />
          <div>
            <h2 id="demo-mode-title" className="text-base font-semibold text-gray-100">Demo mode</h2>
            <p className="mt-0.5 text-xs text-gray-500">Keep the last 48 hours of telemetry history.</p>
          </div>
        </div>
        <div className="flex shrink-0 items-center gap-3">
          {saving ? <Loader2 size={15} className="animate-spin text-gray-400" /> : (
            <span className="text-xs text-gray-400">{enabled === null ? (error ? "Unavailable" : "Loading…") : enabled ? "On" : "Off"}</span>
          )}
          <button type="button" role="switch" aria-label="Demo mode" aria-checked={enabled === true}
            aria-describedby="demo-mode-description" disabled={enabled === null || saving} onClick={() => void toggle()}
            className={`relative h-6 w-11 rounded-full transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-industrial-500 disabled:opacity-50 ${enabled ? "bg-industrial-600" : "bg-gray-700"}`}>
            <span className={`absolute top-1 h-4 w-4 rounded-full bg-white transition-[left] ${enabled ? "left-6" : "left-1"}`} />
          </button>
        </div>
      </div>
      <p id="demo-mode-description" className="mt-4 text-sm text-gray-400">
        When enabled, telemetry history older than 48 hours is deleted automatically, starting now and then every 5 minutes.
        Turning this off stops the 48-hour cleanup. Deleted history cannot be recovered.
      </p>
      <p className="mt-2 text-xs text-gray-500">Normal retention policies continue to apply. Users, settings, and alarms are not part of the 48-hour cleanup.</p>
      {error && <div role="alert" className="mt-3 text-sm text-red-400">{error}{enabled === null && (
        <button type="button" onClick={() => setReload((value) => value + 1)} className="ml-2 underline">Retry</button>
      )}</div>}
      {feedback && <p role="status" className="mt-3 text-sm text-industrial-400">{feedback}</p>}
    </section>
  );
}
