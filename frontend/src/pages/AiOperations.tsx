import { useState, useCallback } from "react";
import {
  scoreAnomaly,
  getAnomalyStats,
  naturalLanguageQuery,
  alarmRationalization,
} from "../api/ai";

// =====================================================
// AI Operations Page — Phase 5 (Anomaly, NL Query, Rationalization)
// =====================================================

type TabId = "anomaly" | "nlquery" | "rationalization";

interface AnomalyResult {
  tagId: string;
  timestamp: string;
  value: number;
  isAnomaly: boolean;
  isWarning: boolean;
  modifiedZScore: number | null;
  median: number | null;
  mad: number | null;
  sampleCount: number;
}

interface WindowStats {
  tagId: string;
  sampleCount: number;
  median: number;
  mad: number;
  min: number;
  max: number;
  mean: number;
  stdDev: number;
  cv: number;
}

interface NlQueryResult {
  question: string;
  answer: string;
  data?: unknown[];
  error?: string;
  engine: string;
  elapsedMs: number;
}

interface AlarmRationalizationReport {
  title: string;
  totalEvents: number;
  windowMinutes: number;
  conclusion: string;
  rootCauses?: { tagId: string; reason: string }[];
  cascades?: { tagId: string; triggeredBy: string }[];
  severityScore?: number;
  recommendations?: string[];
}

export default function AiOperations() {
  const [activeTab, setActiveTab] = useState<TabId>("anomaly");

  return (
    <div className="p-6 max-w-7xl mx-auto">
      <div className="mb-8">
        <h1 className="text-3xl font-bold text-gray-900 dark:text-white">
          🤖 AI Operations
        </h1>
        <p className="mt-2 text-gray-600 dark:text-gray-400">
          Predictive analytics, natural language queries, and alarm
          intelligence.
        </p>
      </div>

      {/* Tabs */}
      <div className="flex gap-1 mb-6 border-b border-gray-200 dark:border-gray-700">
        {(
          [
            ["anomaly", "📊 Anomaly Detection"],
            ["nlquery", "💬 Natural Language Query"],
            ["rationalization", "🚨 Alarm Rationalization"],
          ] as const
        ).map(([id, label]) => (
          <button
            key={id}
            onClick={() => setActiveTab(id)}
            className={`px-5 py-3 text-sm font-medium rounded-t-lg transition-colors ${
              activeTab === id
                ? "bg-blue-600 text-white shadow-sm"
                : "text-gray-600 dark:text-gray-400 hover:text-blue-600 dark:hover:text-blue-400"
            }`}
          >
            {label}
          </button>
        ))}
      </div>

      {/* Tab Content */}
      <div className="min-h-[400px]">
        {activeTab === "anomaly" && <AnomalyTab />}
        {activeTab === "nlquery" && <NaturalLanguageQueryTab />}
        {activeTab === "rationalization" && <RationalizationTab />}
      </div>
    </div>
  );
}

// ──────────────────────────────────────────
// Tab 1: Anomaly Detection
// ──────────────────────────────────────────

function AnomalyTab() {
  const [tagId, setTagId] = useState("");
  const [value, setValue] = useState("");
  const [result, setResult] = useState<AnomalyResult | null>(null);
  const [stats, setStats] = useState<WindowStats | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleScore = useCallback(async () => {
    if (!tagId.trim() || !value.trim()) {
      setError("Tag ID and value are required.");
      return;
    }
    setLoading(true);
    setError(null);
    try {
      const res = await scoreAnomaly({
        tagId: tagId.trim(),
        value: parseFloat(value),
      });
      setResult(res);
      // Also fetch stats
      try {
        const s = await getAnomalyStats(tagId.trim());
        setStats(s);
      } catch {
        setStats(null);
      }
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : "Anomaly scoring failed.");
      setResult(null);
      setStats(null);
    } finally {
      setLoading(false);
    }
  }, [tagId, value]);

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Score Tag Value for Anomaly
        </h2>
        <div className="grid grid-cols-1 md:grid-cols-3 gap-4 mb-4">
          <div>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">
              Tag ID
            </label>
            <input
              type="text"
              value={tagId}
              onChange={(e) => setTagId(e.target.value)}
              placeholder="e.g. Pump_01_Speed"
              className="w-full px-3 py-2 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500"
            />
          </div>
          <div>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">
              Value
            </label>
            <input
              type="number"
              step="any"
              value={value}
              onChange={(e) => setValue(e.target.value)}
              placeholder="e.g. 1450.5"
              className="w-full px-3 py-2 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500"
            />
          </div>
          <div className="flex items-end">
            <button
              onClick={handleScore}
              disabled={loading}
              className="w-full px-4 py-2 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 disabled:cursor-not-allowed transition-colors font-medium"
            >
              {loading ? "Scoring..." : "Score Value"}
            </button>
          </div>
        </div>

        {error && (
          <div className="p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {/* Result */}
      {result && (
        <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
          <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
            Anomaly Score Result
          </h2>
          <div className="grid grid-cols-2 md:grid-cols-4 gap-4">
            <Stat label="Tag ID" value={result.tagId} />
            <Stat label="Value" value={result.value.toFixed(3)} />
            <Stat
              label="Status"
              value={
                result.isAnomaly
                  ? "🔴 Anomaly"
                  : result.isWarning
                    ? "🟡 Warning"
                    : "🟢 Normal"
              }
              highlight={result.isAnomaly || result.isWarning}
            />
            <Stat
              label="Modified Z-Score"
              value={result.modifiedZScore?.toFixed(3) ?? "N/A"}
            />
            <Stat label="Median" value={result.median?.toFixed(3) ?? "N/A"} />
            <Stat label="MAD" value={result.mad?.toFixed(3) ?? "N/A"} />
            <Stat label="Sample Count" value={result.sampleCount.toString()} />
          </div>
        </div>
      )}

      {/* Window Stats */}
      {stats && (
        <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
          <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
            Rolling Window Statistics
          </h2>
          <div className="grid grid-cols-2 md:grid-cols-4 gap-4">
            <Stat label="Samples" value={stats.sampleCount.toString()} />
            <Stat label="Min" value={stats.min.toFixed(3)} />
            <Stat label="Max" value={stats.max.toFixed(3)} />
            <Stat label="Mean" value={stats.mean.toFixed(3)} />
            <Stat label="Median" value={stats.median.toFixed(3)} />
            <Stat label="MAD" value={stats.mad.toFixed(3)} />
            <Stat label="Std Dev" value={stats.stdDev.toFixed(3)} />
            <Stat label="CV" value={(stats.cv * 100).toFixed(1) + "%"} />
          </div>
        </div>
      )}
    </div>
  );
}

// ──────────────────────────────────────────
// Tab 2: Natural Language Query
// ──────────────────────────────────────────

function NaturalLanguageQueryTab() {
  const [question, setQuestion] = useState("");
  const [result, setResult] = useState<NlQueryResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleQuery = useCallback(async () => {
    if (!question.trim()) {
      setError("Please enter a question.");
      return;
    }
    setLoading(true);
    setError(null);
    try {
      const res = await naturalLanguageQuery({
        question: question.trim(),
      });
      setResult(res);
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : "Query failed.");
      setResult(null);
    } finally {
      setLoading(false);
    }
  }, [question]);

  const exampleQueries = [
    "Show me all pumps that are running",
    "What is the temperature in Zone 3?",
    "List tags above 80% in the last hour",
    "Find all alarms for Tank 1 today",
  ];

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Ask a Question About Your Plant
        </h2>
        <div className="flex gap-3 mb-4">
          <input
            type="text"
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
            onKeyDown={(e) => e.key === "Enter" && handleQuery()}
            placeholder='e.g. "Which pumps are running above 80%?"'
            className="flex-1 px-4 py-3 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500 text-base"
          />
          <button
            onClick={handleQuery}
            disabled={loading}
            className="px-6 py-3 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 disabled:cursor-not-allowed transition-colors font-medium"
          >
            {loading ? "Thinking..." : "Ask"}
          </button>
        </div>

        <div className="flex flex-wrap gap-2">
          {exampleQueries.map((q) => (
            <button
              key={q}
              onClick={() => setQuestion(q)}
              className="px-3 py-1.5 text-xs bg-gray-100 dark:bg-gray-700 text-gray-600 dark:text-gray-400 rounded-full hover:bg-blue-100 dark:hover:bg-blue-900/30 hover:text-blue-700 dark:hover:text-blue-400 transition-colors"
            >
              {q}
            </button>
          ))}
        </div>

        {error && (
          <div className="mt-4 p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {/* Result */}
      {result && (
        <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
          <div className="flex items-center justify-between mb-4">
            <h2 className="text-lg font-semibold text-gray-900 dark:text-white">
              Query Result
            </h2>
            <span className="text-xs text-gray-500 dark:text-gray-400">
              Engine: {result.engine} • {result.elapsedMs}ms
            </span>
          </div>
          <p className="text-sm text-gray-600 dark:text-gray-400 mb-4 italic">
            "{result.question}"
          </p>

          {result.error ? (
            <div className="p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
              {result.error}
            </div>
          ) : (
            <div className="prose prose-sm dark:prose-invert max-w-none">
              <pre className="whitespace-pre-wrap font-sans text-sm text-gray-900 dark:text-gray-100 bg-gray-50 dark:bg-gray-900 p-4 rounded-lg">
                {result.answer}
              </pre>
              {result.data && result.data.length > 0 && (
                <div className="mt-4">
                  <h3 className="text-sm font-medium text-gray-700 dark:text-gray-300 mb-2">
                    Data ({result.data.length} rows)
                  </h3>
                  <div className="overflow-x-auto">
                    <table className="min-w-full text-sm">
                      <thead>
                        <tr className="border-b border-gray-200 dark:border-gray-700">
                          {Object.keys(
                            result.data[0] as Record<string, unknown>,
                          ).map((key) => (
                            <th
                              key={key}
                              className="px-3 py-2 text-left font-medium text-gray-600 dark:text-gray-400"
                            >
                              {key}
                            </th>
                          ))}
                        </tr>
                      </thead>
                      <tbody>
                        {result.data.map((row, i) => (
                          <tr
                            key={i}
                            className="border-b border-gray-100 dark:border-gray-800"
                          >
                            {Object.values(row as Record<string, unknown>).map(
                              (val, j) => (
                                <td
                                  key={j}
                                  className="px-3 py-2 text-gray-900 dark:text-gray-100"
                                >
                                  {String(val)}
                                </td>
                              ),
                            )}
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

// ──────────────────────────────────────────
// Tab 3: Alarm Rationalization
// ──────────────────────────────────────────

function RationalizationTab() {
  const [windowMinutes, setWindowMinutes] = useState(15);
  const [result, setResult] = useState<AlarmRationalizationReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleAnalyze = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const res = await alarmRationalization({
        windowMinutes,
      });
      setResult(res);
    } catch (e: unknown) {
      setError(e instanceof Error ? e.message : "Rationalization failed.");
      setResult(null);
    } finally {
      setLoading(false);
    }
  }, [windowMinutes]);

  const severityColor = (score?: number) => {
    if (!score) return "bg-gray-500";
    if (score >= 8) return "bg-red-600";
    if (score >= 5) return "bg-orange-500";
    return "bg-yellow-500";
  };

  return (
    <div className="space-y-6">
      <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
        <h2 className="text-lg font-semibold mb-4 text-gray-900 dark:text-white">
          Alarm Flood Analysis & Root Cause
        </h2>
        <div className="flex items-end gap-4 mb-4">
          <div>
            <label className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">
              Analysis Window (minutes)
            </label>
            <select
              value={windowMinutes}
              onChange={(e) => setWindowMinutes(parseInt(e.target.value))}
              className="px-3 py-2 border border-gray-300 dark:border-gray-600 rounded-lg bg-white dark:bg-gray-700 text-gray-900 dark:text-white focus:ring-2 focus:ring-blue-500 focus:border-blue-500"
            >
              <option value={5}>Last 5 minutes</option>
              <option value={15}>Last 15 minutes</option>
              <option value={30}>Last 30 minutes</option>
              <option value={60}>Last 1 hour</option>
              <option value={120}>Last 2 hours</option>
            </select>
          </div>
          <button
            onClick={handleAnalyze}
            disabled={loading}
            className="px-5 py-2 bg-blue-600 text-white rounded-lg hover:bg-blue-700 disabled:opacity-50 disabled:cursor-not-allowed transition-colors font-medium"
          >
            {loading ? "Analyzing..." : "Run Analysis"}
          </button>
        </div>

        {error && (
          <div className="p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg text-red-700 dark:text-red-400 text-sm">
            {error}
          </div>
        )}
      </div>

      {/* Result */}
      {result && (
        <div className="bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 p-6">
          <div className="flex items-center justify-between mb-6">
            <h2 className="text-lg font-semibold text-gray-900 dark:text-white">
              {result.title}
            </h2>
            <div className="flex items-center gap-3">
              {result.severityScore != null && (
                <div className="flex items-center gap-2">
                  <span className="text-sm text-gray-600 dark:text-gray-400">
                    Severity:
                  </span>
                  <span
                    className={`px-2.5 py-0.5 rounded-full text-white text-sm font-bold ${severityColor(result.severityScore)}`}
                  >
                    {result.severityScore}/10
                  </span>
                </div>
              )}
              <span className="text-sm text-gray-500 dark:text-gray-400">
                {result.totalEvents} events • {result.windowMinutes}min window
              </span>
            </div>
          </div>

          {/* Root Causes */}
          {result.rootCauses && result.rootCauses.length > 0 && (
            <div className="mb-6">
              <h3 className="text-md font-semibold text-red-700 dark:text-red-400 mb-3">
                🔍 Likely Root Causes
              </h3>
              <div className="space-y-2">
                {result.rootCauses.map((rc, i) => (
                  <div
                    key={i}
                    className="p-3 bg-red-50 dark:bg-red-900/20 border border-red-200 dark:border-red-800 rounded-lg"
                  >
                    <span className="font-mono text-sm font-semibold text-red-800 dark:text-red-300">
                      {rc.tagId}
                    </span>
                    <p className="text-sm text-red-700 dark:text-red-400 mt-1">
                      {rc.reason}
                    </p>
                  </div>
                ))}
              </div>
            </div>
          )}

          {/* Cascading Alarms */}
          {result.cascades && result.cascades.length > 0 && (
            <div className="mb-6">
              <h3 className="text-md font-semibold text-orange-700 dark:text-orange-400 mb-3">
                📎 Cascading Alarms
              </h3>
              <div className="space-y-2">
                {result.cascades.map((c, i) => (
                  <div
                    key={i}
                    className="p-3 bg-orange-50 dark:bg-orange-900/20 border border-orange-200 dark:border-orange-800 rounded-lg flex items-center gap-3"
                  >
                    <span className="font-mono text-sm text-orange-800 dark:text-orange-300">
                      {c.tagId}
                    </span>
                    <span className="text-orange-400">→</span>
                    <span className="text-sm text-orange-600 dark:text-orange-400">
                      triggered by {c.triggeredBy}
                    </span>
                  </div>
                ))}
              </div>
            </div>
          )}

          {/* Recommendations */}
          {result.recommendations && result.recommendations.length > 0 && (
            <div className="mb-4">
              <h3 className="text-md font-semibold text-blue-700 dark:text-blue-400 mb-3">
                💡 Recommended Actions
              </h3>
              <ul className="space-y-1.5">
                {result.recommendations.map((rec, i) => (
                  <li
                    key={i}
                    className="flex items-start gap-2 text-sm text-gray-700 dark:text-gray-300"
                  >
                    <span className="text-blue-500 mt-0.5">•</span>
                    {rec}
                  </li>
                ))}
              </ul>
            </div>
          )}

          {/* Conclusion */}
          <div className="p-4 bg-gray-50 dark:bg-gray-900 rounded-lg border border-gray-200 dark:border-gray-700">
            <p className="text-sm text-gray-700 dark:text-gray-300">
              {result.conclusion}
            </p>
          </div>
        </div>
      )}
    </div>
  );
}

// ──────────────────────────────────────────
// Helper Components
// ──────────────────────────────────────────

function Stat({
  label,
  value,
  highlight,
}: {
  label: string;
  value: string;
  highlight?: boolean;
}) {
  return (
    <div>
      <dt className="text-xs font-medium text-gray-500 dark:text-gray-400 uppercase tracking-wide">
        {label}
      </dt>
      <dd
        className={`mt-1 text-sm font-semibold ${
          highlight
            ? "text-red-600 dark:text-red-400"
            : "text-gray-900 dark:text-white"
        }`}
      >
        {value}
      </dd>
    </div>
  );
}
