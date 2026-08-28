import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  CalendarClock,
  CheckCircle2,
  Clock3,
  Download,
  FileBarChart,
  FileText,
  Loader2,
  Mail,
  Pencil,
  Play,
  Plus,
  Power,
  PowerOff,
  RefreshCw,
  Table2,
  Trash2,
  X,
  XCircle,
} from "lucide-react";
import {
  createReportSchedule,
  deleteReportSchedule,
  downloadReportArtifact,
  generateReport,
  getReportLogs,
  getReportSchedules,
  updateReportSchedule,
} from "@/api/client";
import type {
  GenerateReportRequest,
  ReportFormat,
  ReportGenerationLog,
  ReportSchedule,
  ReportScheduleInput,
  ReportType,
} from "@/api/types";
import { useToast } from "@/toast/ToastContext";

const REPORT_TYPES: { value: ReportType; label: string; description: string }[] = [
  {
    value: "DailyProductionSummary",
    label: "Daily Production Summary",
    description: "Output, quality, alarms, and operating-time totals",
  },
  {
    value: "ShiftPerformance",
    label: "Shift Performance",
    description: "Shift-level production and efficiency comparison",
  },
  {
    value: "OeeDowntime",
    label: "OEE & Downtime",
    description: "A/P/Q effectiveness and downtime Pareto analysis",
  },
];

const DEFAULT_TIME_ZONE = Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
const TIME_ZONES = (() => {
  try {
    return Intl.supportedValuesOf("timeZone");
  } catch {
    return ["UTC", DEFAULT_TIME_ZONE];
  }
})();

function reportLabel(value: ReportType): string {
  return REPORT_TYPES.find((item) => item.value === value)?.label ?? value;
}

function formatDate(value: string | null): string {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "—" : date.toLocaleString();
}

function formatDuration(value: number | null): string {
  if (value == null || !Number.isFinite(value)) return "—";
  if (value < 1_000) return `${Math.round(value)} ms`;
  if (value < 60_000) return `${(value / 1_000).toFixed(1)} s`;
  return `${(value / 60_000).toFixed(1)} min`;
}

function splitRecipients(value: string): string[] {
  return Array.from(
    new Set(
      value
        .split(/[,;\n]+/)
        .map((item) => item.trim())
        .filter(Boolean),
    ),
  );
}

function invalidRecipients(recipients: string[]): string[] {
  const email = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
  return recipients.filter((recipient) => !email.test(recipient));
}

function validateCron(expression: string): string | null {
  const parts = expression.trim().split(/\s+/).filter(Boolean);
  if (parts.length !== 5 && parts.length !== 6) {
    return "Use a 5-field cron expression, or 6 fields when seconds are included.";
  }
  if (parts.some((part) => !/^[\dA-Za-z*?,/\-LW#]+$/.test(part))) {
    return "Cron contains unsupported characters.";
  }
  const ranges =
    parts.length === 6
      ? [[0, 59], [0, 59], [0, 23], [1, 31], [1, 12], [0, 7]]
      : [[0, 59], [0, 23], [1, 31], [1, 12], [0, 7]];
  for (let index = 0; index < parts.length; index += 1) {
    const numericValues = parts[index].match(/\d+/g)?.map(Number) ?? [];
    const [min, max] = ranges[index];
    if (numericValues.some((value) => value < min || value > max)) {
      return `Cron field ${index + 1} contains a value outside ${min}–${max}.`;
    }
  }
  return null;
}

function statusTone(status: string): string {
  const value = status.toLowerCase();
  if (value.includes("success") || value.includes("complete") || value.includes("sent")) {
    return "border-emerald-500/30 bg-emerald-500/10 text-emerald-300";
  }
  if (value.includes("fail") || value.includes("error")) {
    return "border-red-500/30 bg-red-500/10 text-red-300";
  }
  if (value.includes("run") || value.includes("process") || value.includes("queue")) {
    return "border-sky-500/30 bg-sky-500/10 text-sky-300";
  }
  return "border-slate-600 bg-slate-800 text-slate-300";
}

function logRecipients(log: ReportGenerationLog): string[] {
  return log.emailRecipients ?? log.recipients ?? [];
}

function logEmailStatus(log: ReportGenerationLog): string {
  if (log.emailStatus) return log.emailStatus;
  if (log.emailSuccess === true) return "Sent";
  if (log.emailSuccess === false) return "Failed";
  return logRecipients(log).length > 0 ? "Pending" : "Not requested";
}

function hasArtifact(log: ReportGenerationLog, format: ReportFormat): boolean {
  if (log.availableFormats?.includes(format)) return true;
  return format === "Pdf" ? Boolean(log.pdfFileName) : Boolean(log.excelFileName);
}

function FormatToggle({
  value,
  selected,
  onChange,
  disabled,
}: {
  value: ReportFormat;
  selected: boolean;
  onChange: (value: ReportFormat) => void;
  disabled?: boolean;
}) {
  const Icon = value === "Pdf" ? FileText : Table2;
  return (
    <button
      type="button"
      onClick={() => onChange(value)}
      disabled={disabled}
      aria-pressed={selected}
      className={`inline-flex items-center gap-2 rounded-lg border px-3 py-2 text-xs font-medium transition-colors disabled:opacity-50 ${
        selected
          ? "border-emerald-500/40 bg-emerald-500/10 text-emerald-300"
          : "border-slate-700 bg-slate-950/40 text-slate-400 hover:border-slate-600"
      }`}
    >
      <Icon size={14} /> {value === "Pdf" ? "PDF" : "Excel"}
      {selected && <CheckCircle2 size={13} />}
    </button>
  );
}

function ScheduleDialog({
  schedule,
  onClose,
  onSaved,
}: {
  schedule: ReportSchedule | null;
  onClose: () => void;
  onSaved: () => Promise<void>;
}) {
  const { addToast } = useToast();
  const [form, setForm] = useState<ReportScheduleInput>(() =>
    schedule
      ? {
          name: schedule.name,
          reportType: schedule.reportType,
          cronExpression: schedule.cronExpression,
          timeZoneId: schedule.timeZoneId,
          formats: [...schedule.formats],
          recipients: [...schedule.recipients],
          windowHours: schedule.windowHours,
          enabled: schedule.enabled,
        }
      : {
          name: "",
          reportType: "DailyProductionSummary",
          cronExpression: "0 6 * * *",
          timeZoneId: DEFAULT_TIME_ZONE,
          formats: ["Pdf"],
          recipients: [],
          windowHours: 24,
          enabled: true,
        },
  );
  const [recipientsText, setRecipientsText] = useState(schedule?.recipients.join(", ") ?? "");
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [submitError, setSubmitError] = useState("");
  const [saving, setSaving] = useState(false);

  const toggleFormat = (format: ReportFormat) => {
    setForm((current) => ({
      ...current,
      formats: current.formats.includes(format)
        ? current.formats.filter((item) => item !== format)
        : [...current.formats, format],
    }));
  };

  const submit = async () => {
    const recipients = splitRecipients(recipientsText);
    const nextErrors: Record<string, string> = {};
    if (!form.name.trim()) nextErrors.name = "Schedule name is required.";
    const cronError = validateCron(form.cronExpression);
    if (cronError) nextErrors.cronExpression = cronError;
    if (!form.timeZoneId.trim()) nextErrors.timeZoneId = "Time zone is required.";
    if (form.formats.length === 0) nextErrors.formats = "Select at least one format.";
    if (!Number.isInteger(form.windowHours) || form.windowHours < 1 || form.windowHours > 720) {
      nextErrors.windowHours = "Window must be a whole number from 1 to 720 hours.";
    }
    const invalid = invalidRecipients(recipients);
    if (invalid.length > 0) nextErrors.recipients = `Invalid email: ${invalid.join(", ")}`;
    setErrors(nextErrors);
    setSubmitError("");
    if (Object.keys(nextErrors).length > 0) return;

    const payload: ReportScheduleInput = {
      ...form,
      name: form.name.trim(),
      cronExpression: form.cronExpression.trim(),
      timeZoneId: form.timeZoneId.trim(),
      recipients,
    };

    setSaving(true);
    try {
      if (schedule) {
        await updateReportSchedule(schedule.id, payload);
      } else {
        await createReportSchedule(payload);
      }
      addToast("success", schedule ? "Schedule updated" : "Schedule created", payload.name);
      await onSaved();
      onClose();
    } catch (err) {
      const message = err instanceof Error ? err.message : "Unexpected error";
      setSubmitError(message);
      addToast(
        "error",
        "Unable to save schedule",
        message,
      );
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/70 p-4" role="presentation">
      <form className="max-h-[92vh] w-full max-w-3xl overflow-y-auto rounded-2xl border border-slate-700 bg-slate-900 shadow-2xl" role="dialog" aria-modal="true" aria-labelledby="schedule-dialog-title" onSubmit={(event) => { event.preventDefault(); void submit(); }}>
        <div className="sticky top-0 z-10 flex items-start justify-between border-b border-slate-800 bg-slate-900 px-5 py-4">
          <div>
            <h2 id="schedule-dialog-title" className="font-semibold text-white">{schedule ? "Edit report schedule" : "Create report schedule"}</h2>
            <p className="mt-1 text-xs text-slate-500">Configure timing, output, window, and email delivery.</p>
          </div>
          <button type="button" onClick={onClose} disabled={saving} className="rounded p-1 text-slate-500 hover:bg-slate-800 hover:text-slate-200" aria-label="Close dialog"><X size={18} /></button>
        </div>

        <div className="space-y-5 p-5">
          {submitError && <div role="alert" className="rounded-lg border border-red-800 bg-red-950/40 px-3 py-2 text-xs text-red-300">{submitError}</div>}
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <label className="text-xs text-slate-400">
              Schedule name
              <input
                value={form.name}
                onChange={(event) => setForm((current) => ({ ...current, name: event.target.value }))}
                placeholder="Morning production report"
                className={`mt-1.5 w-full rounded-lg border bg-slate-950 px-3 py-2 text-sm text-slate-200 placeholder:text-slate-600 focus:outline-none ${errors.name ? "border-red-500" : "border-slate-700 focus:border-emerald-500"}`}
              />
              {errors.name && <span className="mt-1 block text-[11px] text-red-400">{errors.name}</span>}
            </label>
            <label className="text-xs text-slate-400">
              Report template
              <select
                value={form.reportType}
                onChange={(event) => setForm((current) => ({ ...current, reportType: event.target.value as ReportType }))}
                className="mt-1.5 w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-200 focus:border-emerald-500 focus:outline-none"
              >
                {REPORT_TYPES.map((item) => <option key={item.value} value={item.value}>{item.label}</option>)}
              </select>
            </label>
          </div>

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <label className="text-xs text-slate-400">
              Cron expression
              <input
                value={form.cronExpression}
                onChange={(event) => setForm((current) => ({ ...current, cronExpression: event.target.value }))}
                spellCheck={false}
                className={`mt-1.5 w-full rounded-lg border bg-slate-950 px-3 py-2 font-mono text-sm text-slate-200 focus:outline-none ${errors.cronExpression ? "border-red-500" : "border-slate-700 focus:border-emerald-500"}`}
              />
              <span className={`mt-1 block text-[11px] ${errors.cronExpression ? "text-red-400" : "text-slate-600"}`}>
                {errors.cronExpression ?? "Standard 5-field cron; 6-field expressions with seconds are also accepted."}
              </span>
            </label>
            <label className="text-xs text-slate-400">
              IANA time zone
              <input
                value={form.timeZoneId}
                onChange={(event) => setForm((current) => ({ ...current, timeZoneId: event.target.value }))}
                list="report-time-zones"
                className={`mt-1.5 w-full rounded-lg border bg-slate-950 px-3 py-2 text-sm text-slate-200 focus:outline-none ${errors.timeZoneId ? "border-red-500" : "border-slate-700 focus:border-emerald-500"}`}
              />
              <datalist id="report-time-zones">{TIME_ZONES.map((zone) => <option key={zone} value={zone} />)}</datalist>
              {errors.timeZoneId && <span className="mt-1 block text-[11px] text-red-400">{errors.timeZoneId}</span>}
            </label>
          </div>

          <div className="flex flex-wrap gap-2">
            <span className="mr-1 self-center text-[11px] text-slate-500">Presets</span>
            {[
              ["Daily 06:00", "0 6 * * *"],
              ["Every 8 hours", "0 */8 * * *"],
              ["Monday 08:00", "0 8 * * 1"],
            ].map(([label, cron]) => (
              <button key={cron} type="button" onClick={() => setForm((current) => ({ ...current, cronExpression: cron }))} className="rounded-full border border-slate-700 px-2.5 py-1 text-[11px] text-slate-400 hover:border-slate-600 hover:text-slate-200">{label}</button>
            ))}
          </div>

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-[1fr_180px]">
            <label className="text-xs text-slate-400">
              Email recipients
              <textarea
                value={recipientsText}
                onChange={(event) => setRecipientsText(event.target.value)}
                rows={2}
                placeholder="operations@example.com, supervisor@example.com"
                className={`mt-1.5 w-full resize-none rounded-lg border bg-slate-950 px-3 py-2 text-sm text-slate-200 placeholder:text-slate-600 focus:outline-none ${errors.recipients ? "border-red-500" : "border-slate-700 focus:border-emerald-500"}`}
              />
              <span className={`mt-1 block text-[11px] ${errors.recipients ? "text-red-400" : "text-slate-600"}`}>{errors.recipients ?? "Separate addresses with commas, semicolons, or new lines."}</span>
            </label>
            <label className="text-xs text-slate-400">
              Data window (hours)
              <input
                type="number"
                min={1}
                max={720}
                step={1}
                value={form.windowHours}
                onChange={(event) => setForm((current) => ({ ...current, windowHours: Number(event.target.value) }))}
                className={`mt-1.5 w-full rounded-lg border bg-slate-950 px-3 py-2 text-sm text-slate-200 focus:outline-none ${errors.windowHours ? "border-red-500" : "border-slate-700 focus:border-emerald-500"}`}
              />
              {errors.windowHours && <span className="mt-1 block text-[11px] text-red-400">{errors.windowHours}</span>}
            </label>
          </div>

          <div>
            <p className="mb-2 text-xs text-slate-400">Output formats</p>
            <div className="flex flex-wrap gap-2">
              <FormatToggle value="Pdf" selected={form.formats.includes("Pdf")} onChange={toggleFormat} />
              <FormatToggle value="Excel" selected={form.formats.includes("Excel")} onChange={toggleFormat} />
            </div>
            {errors.formats && <span className="mt-1 block text-[11px] text-red-400">{errors.formats}</span>}
          </div>

          <label className="flex items-center gap-3 rounded-lg border border-slate-800 bg-slate-950/50 px-3 py-3 text-sm text-slate-300">
            <input type="checkbox" checked={form.enabled} onChange={(event) => setForm((current) => ({ ...current, enabled: event.target.checked }))} className="h-4 w-4 rounded border-slate-600 bg-slate-800 text-emerald-500" />
            <span><span className="font-medium">Schedule enabled</span><span className="mt-0.5 block text-xs text-slate-500">Disabled schedules retain their configuration but do not run.</span></span>
          </label>
        </div>

        <div className="sticky bottom-0 flex justify-end gap-2 border-t border-slate-800 bg-slate-900 px-5 py-4">
          <button type="button" onClick={onClose} disabled={saving} className="rounded-lg border border-slate-700 px-4 py-2 text-sm text-slate-300 hover:bg-slate-800 disabled:opacity-50">Cancel</button>
          <button type="submit" disabled={saving} className="inline-flex items-center gap-2 rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500 disabled:opacity-50">
            {saving && <Loader2 size={14} className="animate-spin" />} {schedule ? "Save changes" : "Create schedule"}
          </button>
        </div>
      </form>
    </div>
  );
}

export default function ReportsPage() {
  const { addToast } = useToast();
  const [schedules, setSchedules] = useState<ReportSchedule[]>([]);
  const [logs, setLogs] = useState<ReportGenerationLog[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [editing, setEditing] = useState<ReportSchedule | null>(null);
  const [mutatingId, setMutatingId] = useState<string | null>(null);
  const [downloading, setDownloading] = useState<string | null>(null);
  const [generating, setGenerating] = useState(false);
  const [manual, setManual] = useState<GenerateReportRequest>({
    reportType: "DailyProductionSummary",
    formats: ["Pdf"],
    windowHours: 24,
    recipients: [],
  });
  const [manualRecipients, setManualRecipients] = useState("");
  const [manualError, setManualError] = useState<string | null>(null);

  const load = useCallback(async (initial = false) => {
    if (initial) setLoading(true);
    else setRefreshing(true);
    try {
      const [scheduleResult, logResult] = await Promise.all([
        getReportSchedules(),
        getReportLogs(100),
      ]);
      setSchedules(scheduleResult);
      setLogs(logResult);
      setError(null);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Unable to load report data");
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    void load(true);
    const interval = window.setInterval(() => void load(false), 10_000);
    return () => window.clearInterval(interval);
  }, [load]);

  const nextRun = useMemo(
    () =>
      schedules
        .filter((schedule) => schedule.enabled && schedule.nextRunAtUtc)
        .sort(
          (a, b) =>
            new Date(a.nextRunAtUtc!).getTime() - new Date(b.nextRunAtUtc!).getTime(),
        )[0] ?? null,
    [schedules],
  );

  const toggleManualFormat = (format: ReportFormat) => {
    setManual((current) => ({
      ...current,
      formats: current.formats.includes(format)
        ? current.formats.filter((item) => item !== format)
        : [...current.formats, format],
    }));
  };

  const runManualReport = async () => {
    const recipients = splitRecipients(manualRecipients);
    const invalid = invalidRecipients(recipients);
    if (manual.formats.length === 0) {
      setManualError("Select at least one output format.");
      return;
    }
    if (!Number.isInteger(manual.windowHours) || manual.windowHours < 1 || manual.windowHours > 720) {
      setManualError("Window must be a whole number from 1 to 720 hours.");
      return;
    }
    if (invalid.length > 0) {
      setManualError(`Invalid email: ${invalid.join(", ")}`);
      return;
    }
    setManualError(null);
    setGenerating(true);
    try {
      await generateReport({ ...manual, recipients });
      addToast("success", "Report generation started", reportLabel(manual.reportType));
      await load(false);
    } catch (err) {
      addToast("error", "Unable to generate report", err instanceof Error ? err.message : "Unexpected error");
    } finally {
      setGenerating(false);
    }
  };

  const toggleSchedule = async (schedule: ReportSchedule) => {
    setMutatingId(schedule.id);
    try {
      await updateReportSchedule(schedule.id, {
        name: schedule.name,
        reportType: schedule.reportType,
        cronExpression: schedule.cronExpression,
        timeZoneId: schedule.timeZoneId,
        formats: schedule.formats,
        recipients: schedule.recipients,
        windowHours: schedule.windowHours,
        enabled: !schedule.enabled,
      });
      addToast("success", schedule.enabled ? "Schedule disabled" : "Schedule enabled", schedule.name);
      await load(false);
    } catch (err) {
      addToast("error", "Unable to update schedule", err instanceof Error ? err.message : "Unexpected error");
    } finally {
      setMutatingId(null);
    }
  };

  const removeSchedule = async (schedule: ReportSchedule) => {
    if (!window.confirm(`Delete report schedule “${schedule.name}”?`)) return;
    setMutatingId(schedule.id);
    try {
      await deleteReportSchedule(schedule.id);
      addToast("success", "Schedule deleted", schedule.name);
      await load(false);
    } catch (err) {
      addToast("error", "Unable to delete schedule", err instanceof Error ? err.message : "Unexpected error");
    } finally {
      setMutatingId(null);
    }
  };

  const download = async (log: ReportGenerationLog, format: ReportFormat) => {
    const key = `${log.id}:${format}`;
    setDownloading(key);
    try {
      const artifact = await downloadReportArtifact(log.id, format);
      const objectUrl = URL.createObjectURL(artifact.blob);
      const anchor = document.createElement("a");
      anchor.href = objectUrl;
      anchor.download = artifact.fileName;
      anchor.style.display = "none";
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      window.setTimeout(() => URL.revokeObjectURL(objectUrl), 1_000);
      addToast("success", "Download started", artifact.fileName);
    } catch (err) {
      addToast("error", "Unable to download report", err instanceof Error ? err.message : "Unexpected error");
    } finally {
      setDownloading(null);
    }
  };

  if (loading && schedules.length === 0 && logs.length === 0) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center gap-3">
        <Loader2 size={32} className="animate-spin text-emerald-400" />
        <p className="text-sm text-slate-400">Loading report automation…</p>
      </div>
    );
  }

  if (error && schedules.length === 0 && logs.length === 0) {
    return (
      <div className="flex min-h-[420px] flex-col items-center justify-center text-center">
        <AlertTriangle size={42} className="mb-4 text-red-400" />
        <h2 className="text-lg font-semibold text-white">Reports unavailable</h2>
        <p className="mt-2 max-w-xl text-sm text-slate-500">{error}</p>
        <button onClick={() => void load(true)} className="mt-6 inline-flex items-center gap-2 rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-500"><RefreshCw size={15} /> Retry</button>
      </div>
    );
  }

  const succeeded = logs.filter((log) => /success|complete/i.test(log.status)).length;
  const failed = logs.filter((log) => /fail|error/i.test(log.status)).length;

  return (
    <div className="space-y-6">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <div className="flex items-center gap-2">
            <FileBarChart size={22} className="text-emerald-400" />
            <h1 className="text-2xl font-bold tracking-tight text-white">Enterprise Reports</h1>
          </div>
          <p className="mt-1 text-sm text-slate-500">Schedule, generate, email, and securely download production reports</p>
        </div>
        <div className="flex gap-2">
          <button onClick={() => void load(false)} disabled={refreshing} className="inline-flex items-center gap-2 rounded-lg border border-slate-700 bg-slate-900 px-3 py-2 text-sm text-slate-300 hover:bg-slate-800 disabled:opacity-50"><RefreshCw size={14} className={refreshing ? "animate-spin" : ""} /> Refresh</button>
          <button onClick={() => { setEditing(null); setDialogOpen(true); }} className="inline-flex items-center gap-2 rounded-lg bg-emerald-600 px-3 py-2 text-sm font-medium text-white hover:bg-emerald-500"><Plus size={15} /> New schedule</button>
        </div>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-xs text-amber-300"><AlertTriangle size={15} /> Refresh failed; showing the most recent data. {error}</div>
      )}

      <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {[
          ["Enabled schedules", `${schedules.filter((item) => item.enabled).length} / ${schedules.length}`, "Automation configurations", CalendarClock, "text-violet-400"],
          ["Next run", nextRun ? formatDate(nextRun.nextRunAtUtc) : "Not scheduled", nextRun?.name ?? "No enabled schedule", Clock3, "text-sky-400"],
          ["Successful", succeeded.toLocaleString(), "Latest 100 generations", CheckCircle2, "text-emerald-400"],
          ["Failed", failed.toLocaleString(), "Review errors in generation logs", XCircle, failed > 0 ? "text-red-400" : "text-slate-500"],
        ].map(([label, value, detail, Icon, tone]) => (
          <div key={String(label)} className="rounded-xl border border-slate-800/70 bg-slate-900/60 p-4">
            <div className="flex items-start justify-between gap-3"><div className="min-w-0"><p className="text-[11px] font-medium uppercase tracking-wider text-slate-500">{String(label)}</p><p className="mt-1 truncate text-xl font-semibold text-white" title={String(value)}>{String(value)}</p><p className="mt-1 truncate text-xs text-slate-500">{String(detail)}</p></div><Icon size={20} className={`mt-1 shrink-0 ${String(tone)}`} /></div>
          </div>
        ))}
      </section>

      <section className="rounded-2xl border border-slate-800/70 bg-slate-900/60 p-5">
        <div className="mb-5 flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
          <div><div className="flex items-center gap-2"><Play size={18} className="text-emerald-400" /><h2 className="font-semibold text-white">Generate on demand</h2></div><p className="mt-1 text-xs text-slate-500">Create a report immediately; optionally email the generated artifacts.</p></div>
          <span className="rounded-full border border-slate-700 bg-slate-950/50 px-2 py-0.5 text-[11px] text-slate-500">Manual run</span>
        </div>
        <div className="grid grid-cols-1 gap-4 lg:grid-cols-[1.4fr_140px_1.6fr_auto] lg:items-end">
          <label className="text-xs text-slate-400">Template<select value={manual.reportType} onChange={(event) => setManual((current) => ({ ...current, reportType: event.target.value as ReportType }))} className="mt-1.5 w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-200 focus:border-emerald-500 focus:outline-none">{REPORT_TYPES.map((item) => <option key={item.value} value={item.value}>{item.label}</option>)}</select></label>
          <label className="text-xs text-slate-400">Window hours<input type="number" min={1} max={720} step={1} value={manual.windowHours} onChange={(event) => setManual((current) => ({ ...current, windowHours: Number(event.target.value) }))} className="mt-1.5 w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-200 focus:border-emerald-500 focus:outline-none" /></label>
          <label className="text-xs text-slate-400">Recipients (optional)<input value={manualRecipients} onChange={(event) => setManualRecipients(event.target.value)} placeholder="ops@example.com, supervisor@example.com" className="mt-1.5 w-full rounded-lg border border-slate-700 bg-slate-950 px-3 py-2 text-sm text-slate-200 placeholder:text-slate-600 focus:border-emerald-500 focus:outline-none" /></label>
          <button onClick={() => void runManualReport()} disabled={generating} className="inline-flex h-[38px] items-center justify-center gap-2 rounded-lg bg-emerald-600 px-4 text-sm font-medium text-white hover:bg-emerald-500 disabled:opacity-50">{generating ? <Loader2 size={15} className="animate-spin" /> : <Play size={15} />} Generate</button>
        </div>
        <div className="mt-4 flex flex-wrap items-center gap-2"><span className="mr-1 text-xs text-slate-500">Formats</span><FormatToggle value="Pdf" selected={manual.formats.includes("Pdf")} onChange={toggleManualFormat} disabled={generating} /><FormatToggle value="Excel" selected={manual.formats.includes("Excel")} onChange={toggleManualFormat} disabled={generating} />{manualError && <span className="ml-2 text-xs text-red-400">{manualError}</span>}</div>
      </section>

      <section className="overflow-hidden rounded-2xl border border-slate-800/70 bg-slate-900/60">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4"><div><h2 className="font-semibold text-white">Schedules</h2><p className="mt-0.5 text-xs text-slate-500">Cron-based report automation and distribution</p></div><span className="text-xs text-slate-500">{schedules.length} total</span></div>
        {schedules.length === 0 ? (
          <div className="flex flex-col items-center justify-center py-14 text-center"><CalendarClock size={38} className="mb-3 text-slate-600" /><p className="text-sm text-slate-400">No report schedules yet</p><button onClick={() => { setEditing(null); setDialogOpen(true); }} className="mt-4 inline-flex items-center gap-2 rounded-lg border border-slate-700 px-3 py-2 text-xs text-slate-300 hover:bg-slate-800"><Plus size={13} /> Create the first schedule</button></div>
        ) : (
          <div className="overflow-x-auto"><table className="w-full min-w-[1000px] text-left text-sm"><thead className="border-b border-slate-800 bg-slate-950/40 text-[11px] uppercase tracking-wider text-slate-500"><tr><th className="px-4 py-3 font-medium">Schedule</th><th className="px-4 py-3 font-medium">Timing</th><th className="px-4 py-3 font-medium">Delivery</th><th className="px-4 py-3 font-medium">Next run</th><th className="px-4 py-3 font-medium">Last run</th><th className="px-4 py-3 text-right font-medium">Actions</th></tr></thead><tbody>
            {schedules.map((schedule) => (
              <tr key={schedule.id} className="border-b border-slate-800/50 last:border-0 hover:bg-slate-800/25">
                <td className="px-4 py-3"><div className="flex items-center gap-2"><span className={`h-2 w-2 rounded-full ${schedule.enabled ? "bg-emerald-400" : "bg-slate-600"}`} /><div><div className="font-medium text-slate-200">{schedule.name}</div><div className="text-[11px] text-slate-500">{reportLabel(schedule.reportType)} · {schedule.windowHours}h</div></div></div></td>
                <td className="px-4 py-3"><div className="font-mono text-xs text-slate-300">{schedule.cronExpression}</div><div className="mt-0.5 text-[11px] text-slate-500">{schedule.timeZoneId}</div></td>
                <td className="px-4 py-3"><div className="flex gap-1">{schedule.formats.map((format) => <span key={format} className="rounded border border-slate-700 px-1.5 py-0.5 text-[10px] text-slate-400">{format === "Pdf" ? "PDF" : "XLSX"}</span>)}</div><div className="mt-1 flex items-center gap-1 text-[11px] text-slate-500"><Mail size={11} /> {schedule.recipients.length ? `${schedule.recipients.length} recipient${schedule.recipients.length === 1 ? "" : "s"}` : "No email"}</div></td>
                <td className="px-4 py-3 text-xs text-slate-400">{schedule.enabled ? formatDate(schedule.nextRunAtUtc) : <span className="text-slate-600">Disabled</span>}</td>
                <td className="px-4 py-3 text-xs text-slate-500">{formatDate(schedule.lastRunAtUtc)}</td>
                <td className="px-4 py-3"><div className="flex justify-end gap-1"><button onClick={() => void toggleSchedule(schedule)} disabled={mutatingId === schedule.id} title={schedule.enabled ? "Disable" : "Enable"} className="rounded p-2 text-slate-500 hover:bg-slate-800 hover:text-slate-200 disabled:opacity-40">{mutatingId === schedule.id ? <Loader2 size={14} className="animate-spin" /> : schedule.enabled ? <PowerOff size={14} /> : <Power size={14} />}</button><button onClick={() => { setEditing(schedule); setDialogOpen(true); }} title="Edit" className="rounded p-2 text-slate-500 hover:bg-slate-800 hover:text-sky-300"><Pencil size={14} /></button><button onClick={() => void removeSchedule(schedule)} disabled={mutatingId === schedule.id} title="Delete" className="rounded p-2 text-slate-500 hover:bg-red-500/10 hover:text-red-400 disabled:opacity-40"><Trash2 size={14} /></button></div></td>
              </tr>
            ))}
          </tbody></table></div>
        )}
      </section>

      <section className="overflow-hidden rounded-2xl border border-slate-800/70 bg-slate-900/60">
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-4"><div><h2 className="font-semibold text-white">Generation Logs</h2><p className="mt-0.5 text-xs text-slate-500">Status, timing, email delivery, errors, and artifacts</p></div><span className="text-xs text-slate-500">Latest {logs.length}</span></div>
        {logs.length === 0 ? (
          <div className="flex flex-col items-center justify-center py-14 text-center"><FileBarChart size={38} className="mb-3 text-slate-600" /><p className="text-sm text-slate-400">No reports have been generated</p><p className="mt-1 text-xs text-slate-600">Run a report manually or wait for an enabled schedule.</p></div>
        ) : (
          <div className="overflow-x-auto"><table className="w-full min-w-[1100px] text-left text-sm"><thead className="border-b border-slate-800 bg-slate-950/40 text-[11px] uppercase tracking-wider text-slate-500"><tr><th className="px-4 py-3 font-medium">Report</th><th className="px-4 py-3 font-medium">Status</th><th className="px-4 py-3 font-medium">Started</th><th className="px-4 py-3 font-medium">Duration</th><th className="px-4 py-3 font-medium">Email</th><th className="px-4 py-3 font-medium">Result</th><th className="px-4 py-3 text-right font-medium">Artifacts</th></tr></thead><tbody>
            {logs.map((log) => (
              <tr key={log.id} className="border-b border-slate-800/50 last:border-0 align-top hover:bg-slate-800/25">
                <td className="px-4 py-3"><div className="font-medium text-slate-200">{reportLabel(log.reportType)}</div><div className="mt-0.5 font-mono text-[11px] text-slate-600">Run #{log.id}{log.scheduleId != null ? ` · schedule ${log.scheduleId}` : " · manual"}</div></td>
                <td className="px-4 py-3"><span className={`inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-medium ${statusTone(log.status)}`}>{/run|process|queue/i.test(log.status) && <Loader2 size={11} className="animate-spin" />}{log.status}</span></td>
                <td className="px-4 py-3 text-xs text-slate-400">{formatDate(log.startedAtUtc)}<div className="mt-0.5 text-[11px] text-slate-600">Completed {formatDate(log.completedAtUtc)}</div></td>
                <td className="px-4 py-3 font-mono text-xs text-slate-400">{formatDuration(log.durationMs)}</td>
                <td className="px-4 py-3"><div className="flex items-center gap-1.5 text-xs text-slate-400"><Mail size={12} /><span className={statusTone(logEmailStatus(log)).split(" ").find((item) => item.startsWith("text-"))}>{logEmailStatus(log)}</span></div>{logRecipients(log).length > 0 && <div className="mt-1 max-w-[220px] truncate text-[11px] text-slate-600" title={logRecipients(log).join(", ")}>{logRecipients(log).join(", ")}</div>}{log.emailMessage && <div className="mt-1 max-w-[220px] truncate text-[11px] text-slate-600" title={log.emailMessage}>{log.emailMessage}</div>}</td>
                <td className="max-w-[320px] px-4 py-3">{log.errorMessage ? <div className="flex items-start gap-1.5 text-xs text-red-300" title={log.errorMessage}><AlertTriangle size={13} className="mt-0.5 shrink-0" /><span className="line-clamp-2">{log.errorMessage}</span></div> : <span className="inline-flex items-center gap-1 text-xs text-emerald-400"><CheckCircle2 size={13} /> No errors</span>}</td>
                <td className="px-4 py-3"><div className="flex justify-end gap-1">{hasArtifact(log, "Pdf") && <button onClick={() => void download(log, "Pdf")} disabled={downloading === `${log.id}:Pdf`} title={`Download ${log.pdfFileName ?? "PDF report"}`} className="inline-flex items-center gap-1 rounded-lg border border-slate-700 px-2.5 py-1.5 text-[11px] text-slate-300 hover:border-red-500/40 hover:text-red-300 disabled:opacity-50">{downloading === `${log.id}:Pdf` ? <Loader2 size={12} className="animate-spin" /> : <Download size={12} />} PDF</button>}{hasArtifact(log, "Excel") && <button onClick={() => void download(log, "Excel")} disabled={downloading === `${log.id}:Excel`} title={`Download ${log.excelFileName ?? "Excel report"}`} className="inline-flex items-center gap-1 rounded-lg border border-slate-700 px-2.5 py-1.5 text-[11px] text-slate-300 hover:border-emerald-500/40 hover:text-emerald-300 disabled:opacity-50">{downloading === `${log.id}:Excel` ? <Loader2 size={12} className="animate-spin" /> : <Download size={12} />} XLSX</button>}{!hasArtifact(log, "Pdf") && !hasArtifact(log, "Excel") && <span className="text-xs text-slate-600">Pending</span>}</div></td>
              </tr>
            ))}
          </tbody></table></div>
        )}
      </section>

      {dialogOpen && <ScheduleDialog schedule={editing} onClose={() => setDialogOpen(false)} onSaved={() => load(false)} />}
    </div>
  );
}
