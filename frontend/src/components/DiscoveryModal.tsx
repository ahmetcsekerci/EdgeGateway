// =====================================================
// EdgeGateway — Tag Discovery Scanner Modal (Wizard)
// =====================================================

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  discoverTags,
  getDiscoveryProgress,
  importDiscoveredTags,
} from "@/api/client";
import type { TagDefinition, DiscoveryProgress } from "@/api/types";
import {
  Loader2,
  Search,
  X,
  CheckCircle,
  AlertTriangle,
  Server,
  ChevronRight,
  ChevronLeft,
  Radio,
  Wifi,
  Cpu,
} from "lucide-react";

// --------------- Constants ---------------
type WizardStep = "select" | "scanning" | "review" | "done";

const ADAPTER_OPTIONS = [
  {
    value: "OPC-UA",
    label: "OPC UA",
    icon: Server,
    hint: "opc.tcp://<host>:4840 — Browse UA server address space",
  },
  {
    value: "Modbus",
    label: "Modbus TCP",
    icon: Cpu,
    hint: "<host>:502 — Scan Modbus coils & holding registers",
  },
  {
    value: "MQTT",
    label: "MQTT Broker",
    icon: Wifi,
    hint: "<host>:1883 — Subscribe to discover reported topics",
  },
] as const;

// --------------- Input Normalization ---------------

/** Map UI-friendly protocol names to backend adapterType values. */
function normalizeAdapterType(uiType: string): string {
  const map: Record<string, string> = {
    "OPC-UA": "opcua",
    Modbus: "modbus",
    MQTT: "mqtt",
  };
  return map[uiType] ?? uiType.toLowerCase();
}

/** Auto-prepend protocol scheme (e.g., "opc.tcp://") for OPC UA endpoints,
 *  so users can type "opc-plc:50000" without the full URL. */
function normalizeConnectionString(adapterType: string, raw: string): string {
  if (!raw) return raw;

  // Already a full URL — pass through unchanged
  if (raw.includes("://")) return raw;

  // Strip any whitespace the user might have accidentally added
  const trimmed = raw.trim();

  // OPC UA: auto-prepend opc.tcp://
  if (adapterType === "OPC-UA") {
    return `opc.tcp://${trimmed}`;
  }

  // Modbus & MQTT pass through as-is (host:port)
  return trimmed;
}

// --------------- Component ---------------
interface Props {
  open: boolean;
  onClose: () => void;
  onImported: () => void; // callback to refresh tag list
}

export default function DiscoveryModal({ open, onClose, onImported }: Props) {
  // Step state
  const [step, setStep] = useState<WizardStep>("select");

  // Step 1 — adapter selection
  const [adapterType, setAdapterType] = useState("OPC-UA");
  const [connectionString, setConnectionString] = useState("");

  // Step 2 — scan progress
  const [progress, setProgress] = useState<DiscoveryProgress | null>(null);
  const [scanError, setScanError] = useState<string | null>(null);
  const pollingRef = useRef<ReturnType<typeof setInterval> | null>(null);

  // Step 3 — discovered tags & selection
  const [discoveredTags, setDiscoveredTags] = useState<TagDefinition[]>([]);
  const [selectedIds, setSelectedIds] = useState<Set<string>>(new Set());
  const [tagFilter, setTagFilter] = useState("");
  const [importing, setImporting] = useState(false);

  // Filtrelenmiş görünüm — bir OPC UA sunucusu yüzlerce düğüm döndürebilir.
  const visibleTags = useMemo(() => {
    const q = tagFilter.trim().toLowerCase();
    if (!q) return discoveredTags;
    return discoveredTags.filter(
      (t) =>
        t.tagId.toLowerCase().includes(q) ||
        (t.name ?? "").toLowerCase().includes(q),
    );
  }, [discoveredTags, tagFilter]);

  const allVisibleSelected =
    visibleTags.length > 0 && visibleTags.every((t) => selectedIds.has(t.tagId));

  // Step 4 — result
  const [importResult, setImportResult] = useState<{
    imported: number;
    failed: number;
    subscribed: number;
    error?: string;
  } | null>(null);

  // ---------- Reset on close/open ----------
  const reset = useCallback(() => {
    setStep("select");
    setProgress(null);
    setScanError(null);
    setDiscoveredTags([]);
    setSelectedIds(new Set());
    setTagFilter("");
    setImportResult(null);
    if (pollingRef.current) clearInterval(pollingRef.current);
  }, []);

  useEffect(() => {
    if (!open) reset();
  }, [open, reset]);

  // Cleanup polling on unmount
  useEffect(() => {
    return () => {
      if (pollingRef.current) clearInterval(pollingRef.current);
    };
  }, []);

  // ---------- Step 1 → 2: Start discovery ----------
  //
  // Backend /api/tags/discover SENKRONDUR: tarama bitince sonucu döndürür.
  // Bu yüzden tek bir POST atılır ve istek uçuştayken ilerleme uç noktası
  // yalnızca GÖRSEL geri bildirim için yoklanır. (Önceki sürüm tarama bitince
  // ikinci bir POST atarak taramayı baştan çalıştırıyordu.)
  const startDiscovery = async () => {
    setScanError(null);
    setProgress(null);
    setDiscoveredTags([]);
    setSelectedIds(new Set());
    setTagFilter("");
    setStep("scanning");

    // Normalize input before sending to backend
    const normalizedType = normalizeAdapterType(adapterType);
    const normalizedConnection = normalizeConnectionString(
      adapterType,
      connectionString,
    );

    // Canlı ilerleme göstergesi (tarama sürerken).
    pollingRef.current = setInterval(async () => {
      try {
        setProgress(await getDiscoveryProgress());
      } catch (err) {
        // İlerleme yoklaması kritik değil — taramayı bozmasın.
        console.debug("Discovery progress poll failed:", err);
      }
    }, 1000);

    try {
      const result = await discoverTags({
        adapterType: normalizedType,
        connectionString: normalizedConnection || undefined,
      });

      stopPolling();
      setProgress(result.progress);
      setDiscoveredTags(result.tags);

      // Sunucu taradı ama hiçbir şey bulamadıysa NEDENİNİ göster.
      if (result.tags.length === 0 && result.progress?.errorMessage) {
        setScanError(result.progress.errorMessage);
      }

      setStep("review");
    } catch (err) {
      console.error("Discovery API Error:", err);
      stopPolling();
      setScanError(
        err instanceof Error ? err.message : "Discovery request failed",
      );
      // "scanning" adımında kal ki hata mesajı ve "Back" düğmesi görünsün.
    }
  };

  const stopPolling = () => {
    if (pollingRef.current) {
      clearInterval(pollingRef.current);
      pollingRef.current = null;
    }
  };

  // ---------- Step 3 → 4: Import selected ----------
  const handleImport = async () => {
    const tagsToImport = discoveredTags.filter((t) => selectedIds.has(t.tagId));
    if (tagsToImport.length === 0) return;

    setImporting(true);
    try {
      const result = await importDiscoveredTags(tagsToImport);
      setImportResult({
        imported: result.imported,
        failed: Math.max(0, tagsToImport.length - result.imported),
        subscribed: result.subscribed,
      });
      setStep("done");
    } catch (err) {
      console.error("Tag import failed:", err);
      setImportResult({
        imported: 0,
        failed: tagsToImport.length,
        subscribed: 0,
        error: err instanceof Error ? err.message : "Import request failed",
      });
      setStep("done");
    } finally {
      setImporting(false);
    }
  };

  // ---------- Selection helpers ----------
  const toggleSelect = (tagId: string) => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (next.has(tagId)) next.delete(tagId);
      else next.add(tagId);
      return next;
    });
  };

  /** Yalnızca görünen (filtrelenmiş) etiketleri toplu seçer/kaldırır. */
  const toggleAllVisible = () => {
    setSelectedIds((prev) => {
      const next = new Set(prev);
      if (allVisibleSelected) {
        for (const t of visibleTags) next.delete(t.tagId);
      } else {
        for (const t of visibleTags) next.add(t.tagId);
      }
      return next;
    });
  };

  // ---------- Not open → nothing ----------
  if (!open) return null;

  // ---------- Render ----------
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-2xl mx-4 max-h-[90vh] flex flex-col">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-3 border-b border-gray-800 shrink-0">
          <div className="flex items-center gap-2">
            <Search size={18} className="text-industrial-400" />
            <h3 className="text-sm font-semibold text-white">
              Tag Discovery Scanner
            </h3>
          </div>
          <button
            onClick={() => {
              stopPolling();
              onClose();
            }}
            className="text-gray-500 hover:text-white"
          >
            <X size={18} />
          </button>
        </div>

        {/* Body — scrollable */}
        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {/* ===================== STEP 1: Select adapter ===================== */}
          {step === "select" && (
            <>
              <p className="text-gray-400 text-sm">
                Select the protocol and connection details to scan your
                industrial network for available tags.
              </p>

              {/* Adapter type cards */}
              <div className="grid gap-2">
                {ADAPTER_OPTIONS.map((opt) => {
                  const Icon = opt.icon;
                  const active = adapterType === opt.value;
                  return (
                    <button
                      key={opt.value}
                      onClick={() => setAdapterType(opt.value)}
                      className={`flex items-start gap-3 p-3 rounded-lg border text-left transition-all ${
                        active
                          ? "border-industrial-500 bg-industrial-500/10"
                          : "border-gray-700 bg-gray-800/50 hover:border-gray-600"
                      }`}
                    >
                      <Radio
                        size={16}
                        className={`mt-0.5 shrink-0 ${
                          active ? "text-industrial-400" : "text-gray-600"
                        }`}
                      />
                      <div className="flex-1">
                        <div className="flex items-center gap-2">
                          <Icon
                            size={16}
                            className={
                              active ? "text-industrial-400" : "text-gray-500"
                            }
                          />
                          <span className="text-sm font-medium text-gray-200">
                            {opt.label}
                          </span>
                        </div>
                        <p className="text-xs text-gray-500 mt-0.5">
                          {opt.hint}
                        </p>
                      </div>
                    </button>
                  );
                })}
              </div>

              {/* Connection string */}
              <div>
                <label className="block text-xs text-gray-400 mb-1">
                  Connection Host:Port (optional)
                </label>
                <input
                  type="text"
                  value={connectionString}
                  onChange={(e) => setConnectionString(e.target.value)}
                  placeholder={
                    adapterType === "OPC-UA"
                      ? "localhost:4840"
                      : adapterType === "Modbus"
                        ? "192.168.1.100:502"
                        : "localhost:1883"
                  }
                  className="w-full px-3 py-2 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600"
                />
              </div>

              {/* Start button */}
              <div className="flex justify-end pt-2">
                <button
                  onClick={startDiscovery}
                  className="flex items-center gap-2 px-5 py-2 rounded text-sm bg-industrial-600 text-white hover:bg-industrial-500"
                >
                  <Search size={14} />
                  Start Scan
                </button>
              </div>
            </>
          )}

          {/* ===================== STEP 2: Scanning ===================== */}
          {step === "scanning" && (
            <div className="space-y-4">
              <div className="flex items-center gap-3">
                <Loader2
                  size={20}
                  className="animate-spin text-industrial-400"
                />
                <span className="text-sm text-gray-200">
                  Scanning{" "}
                  <span className="text-industrial-400 font-mono">
                    {adapterType}
                  </span>{" "}
                  network...
                </span>
              </div>

              {/* Progress bar */}
              <div className="w-full bg-gray-800 rounded-full h-2 overflow-hidden">
                <div
                  className="bg-industrial-500 h-2 rounded-full transition-all duration-500"
                  style={{
                    width: progress
                      ? `${Math.min(
                          100,
                          Math.round(
                            (progress.tagsDiscovered /
                              Math.max(1, progress.totalScanned || 50)) *
                              100,
                          ),
                        )}%`
                      : "0%",
                  }}
                />
              </div>

              {/* Stats grid */}
              {progress && (
                <div className="grid grid-cols-3 gap-3">
                  <StatBadge
                    label="Tags Found"
                    value={progress.tagsDiscovered}
                    color="industrial"
                  />
                  <StatBadge
                    label="Nodes Scanned"
                    value={progress.totalScanned}
                    color="gray"
                  />
                  <StatBadge
                    label="Errors"
                    value={progress.errors}
                    color={progress.errors > 0 ? "red" : "gray"}
                  />
                </div>
              )}

              {/* Current address */}
              {progress?.currentAddress && (
                <p className="text-xs text-gray-500 font-mono truncate">
                  Current: {progress.currentAddress}
                </p>
              )}

              {/* Error */}
              {scanError && (
                <div className="px-4 py-2 rounded bg-red-900/40 border border-red-800 text-red-300 text-sm flex items-center justify-between">
                  <span className="flex items-center gap-2">
                    <AlertTriangle size={14} />
                    {scanError}
                  </span>
                  <button
                    onClick={() => {
                      setScanError(null);
                      setStep("select");
                    }}
                    className="text-xs underline hover:text-white"
                  >
                    Back
                  </button>
                </div>
              )}
            </div>
          )}

          {/* ===================== STEP 3: Review discovered tags ===================== */}
          {step === "review" && discoveredTags.length === 0 && (
            <div className="text-center py-8 space-y-3">
              <AlertTriangle size={36} className="mx-auto text-yellow-500" />
              <p className="text-gray-400 text-sm">
                No tags were discovered on the {adapterType} network.
              </p>

              {/* Sunucunun bildirdiği gerçek hata — teşhis için kritik. */}
              {scanError && (
                <p className="text-red-300 text-xs font-mono px-4 break-words">
                  {scanError}
                </p>
              )}

              <p className="text-gray-600 text-xs font-mono">
                {normalizeAdapterType(adapterType)} ·{" "}
                {normalizeConnectionString(adapterType, connectionString) ||
                  "(default endpoint)"}
              </p>

              {progress && (
                <p className="text-gray-600 text-xs">
                  {progress.totalScanned} nodes scanned · {progress.errors}{" "}
                  errors
                </p>
              )}

              <button
                onClick={() => setStep("select")}
                className="text-industrial-400 text-sm underline hover:text-industrial-300"
              >
                Try a different protocol
              </button>
            </div>
          )}

          {step === "review" && discoveredTags.length > 0 && (
            <>
              <div className="flex items-center justify-between gap-3 flex-wrap">
                <p className="text-sm text-gray-300">
                  Found{" "}
                  <span className="text-industrial-400 font-semibold">
                    {discoveredTags.length}
                  </span>{" "}
                  tags
                  {tagFilter && (
                    <>
                      {" "}
                      ·{" "}
                      <span className="text-industrial-400 font-semibold">
                        {visibleTags.length}
                      </span>{" "}
                      shown
                    </>
                  )}
                  . Select the tags you want to import.
                </p>
                <button
                  onClick={toggleAllVisible}
                  className="text-xs text-industrial-400 hover:text-industrial-300 underline shrink-0"
                >
                  {allVisibleSelected ? "Deselect All" : "Select All"}
                  {tagFilter ? " (filtered)" : ""}
                </button>
              </div>

              {/* Filter — 500+ düğüm dönebilir; aranmadan seçim yapmak pratik değil. */}
              <div className="relative">
                <Search
                  size={13}
                  className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
                />
                <input
                  type="text"
                  value={tagFilter}
                  onChange={(e) => setTagFilter(e.target.value)}
                  placeholder="Filter by name or node id (e.g. FastUInt, Boiler)…"
                  className="w-full pl-8 pr-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-xs text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600"
                />
              </div>

              {/* Tag table.
                  table-fixed + break-all ZORUNLU: OPC UA NodeId'leri çok uzun
                  olabilir (opc-plc'de özel karakterli bir düğüm var) ve sabit
                  yerleşim olmadan tablo ~29000px genişleyip Name/Type
                  sütunlarını ekranın dışına itiyordu. */}
              <div className="border border-gray-700 rounded-lg max-h-64 overflow-y-auto overflow-x-hidden">
                <table className="w-full table-fixed text-xs">
                  <thead className="bg-gray-950 text-gray-400 sticky top-0 z-10">
                    <tr>
                      <th className="px-2 py-2 w-8 text-center">✓</th>
                      <th className="px-2 py-2 text-left w-[45%]">Tag ID</th>
                      <th className="px-2 py-2 text-left w-[35%]">Name</th>
                      <th className="px-2 py-2 text-left w-[15%]">Type</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-gray-800">
                    {visibleTags.map((t) => (
                      <tr
                        key={t.tagId}
                        className={`hover:bg-gray-800/40 cursor-pointer ${
                          selectedIds.has(t.tagId) ? "bg-industrial-500/10" : ""
                        }`}
                        onClick={() => toggleSelect(t.tagId)}
                      >
                        <td className="px-2 py-2 text-center align-top">
                          <input
                            type="checkbox"
                            checked={selectedIds.has(t.tagId)}
                            onChange={() => toggleSelect(t.tagId)}
                            onClick={(e) => e.stopPropagation()}
                            className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
                          />
                        </td>
                        <td
                          className="px-2 py-2 text-gray-200 font-mono break-all align-top"
                          title={t.tagId}
                        >
                          {t.tagId}
                        </td>
                        <td
                          className="px-2 py-2 text-gray-300 break-all align-top"
                          title={t.name}
                        >
                          {t.name || "—"}
                        </td>
                        <td className="px-2 py-2 text-gray-500 align-top">
                          {t.dataType}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>

                {visibleTags.length === 0 && (
                  <div className="px-3 py-6 text-center text-gray-500 text-xs">
                    No discovered tags match “{tagFilter}”.
                  </div>
                )}
              </div>

              {/* Action buttons */}
              <div className="flex justify-between pt-2">
                <button
                  onClick={() => {
                    stopPolling();
                    setStep("select");
                  }}
                  className="flex items-center gap-1 px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
                >
                  <ChevronLeft size={14} />
                  New Scan
                </button>
                <button
                  onClick={handleImport}
                  disabled={selectedIds.size === 0 || importing}
                  className="flex items-center gap-2 px-5 py-2 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
                >
                  {importing && <Loader2 size={12} className="animate-spin" />}
                  Import {selectedIds.size} Tag
                  {selectedIds.size !== 1 ? "s" : ""}
                  <ChevronRight size={14} />
                </button>
              </div>
            </>
          )}

          {/* ===================== STEP 4: Done ===================== */}
          {step === "done" && importResult && (
            <div className="text-center py-6 space-y-4">
              {importResult.imported > 0 ? (
                <CheckCircle size={44} className="mx-auto text-green-400" />
              ) : (
                <AlertTriangle size={44} className="mx-auto text-red-400" />
              )}
              <div>
                <p className="text-lg font-semibold text-white">
                  {importResult.imported > 0
                    ? "Import Complete"
                    : "Import Failed"}
                </p>
                <p className="text-sm text-gray-400 mt-1">
                  {importResult.imported} tag
                  {importResult.imported !== 1 ? "s" : ""} imported
                  {importResult.failed > 0
                    ? `, ${importResult.failed} failed`
                    : ""}
                </p>
                {importResult.imported > 0 && (
                  <p className="text-xs text-industrial-400 mt-1">
                    {importResult.subscribed} tag
                    {importResult.subscribed !== 1 ? "s" : ""} now subscribed on
                    the live pipeline
                  </p>
                )}
                {importResult.error && (
                  <p className="text-xs text-red-300 font-mono mt-2 px-4 break-words">
                    {importResult.error}
                  </p>
                )}
              </div>
              <button
                onClick={() => {
                  stopPolling();
                  onImported();
                  onClose();
                }}
                className="px-5 py-2 rounded text-sm bg-industrial-600 text-white hover:bg-industrial-500"
              >
                Done
              </button>
            </div>
          )}
        </div>

        {/* Footer — step indicators */}
        <div className="px-5 py-2.5 border-t border-gray-800 shrink-0 flex items-center justify-center gap-2">
          {(["select", "scanning", "review", "done"] as WizardStep[]).map(
            (s, i) => {
              let color = "bg-gray-700 text-gray-500";
              if (s === step) color = "bg-industrial-600 text-white";
              else if (
                (step === "review" && (s === "select" || s === "scanning")) ||
                (step === "done" && s !== "done")
              ) {
                color = "bg-green-700 text-green-300";
              }
              return (
                <div
                  key={s}
                  className={`w-6 h-6 rounded-full flex items-center justify-center text-xs font-medium ${color}`}
                >
                  {step === "done" && s !== "done" ? (
                    <CheckCircle size={12} />
                  ) : (
                    i + 1
                  )}
                </div>
              );
            },
          )}
        </div>
      </div>
    </div>
  );
}

// ---------- Tiny stat badge ----------
function StatBadge({
  label,
  value,
  color,
}: {
  label: string;
  value: number;
  color: "industrial" | "gray" | "red";
}) {
  const colorMap = {
    industrial: "border-industrial-700 text-industrial-300",
    gray: "border-gray-700 text-gray-300",
    red: "border-red-700 text-red-300",
  };
  return (
    <div className={`px-3 py-2 rounded border text-center ${colorMap[color]}`}>
      <div className="text-lg font-semibold">{value}</div>
      <div className="text-[10px] uppercase tracking-wider opacity-70">
        {label}
      </div>
    </div>
  );
}
