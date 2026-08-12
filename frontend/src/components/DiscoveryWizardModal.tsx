import { useEffect, useMemo, useState } from "react";
import { X, Search, Loader2, Radar, CheckCircle2, XCircle, Cpu, Radio, Network } from "lucide-react";
import {
  discoverDevices,
  createAdapter,
  getAdapterCommissioning,
  ADAPTER_PROTOCOLS,
  type CommissioningReport,
  type DiscoveredDevice,
} from "@/api/adapters";
import { useToast } from "@/toast/ToastContext";

type Step = 1 | 2 | 3 | 4;

function defaultPort(proto: string): number {
  const s = proto.toLowerCase();
  return s.includes("opc") ? 50000 : s.includes("modbus") ? 502 : 1883;
}
function protoKey(p: string): "opcua" | "modbus" | "mqtt" {
  const s = p.toLowerCase();
  return s.includes("opc") ? "opcua" : s.includes("modbus") ? "modbus" : "mqtt";
}
const PROTO_ICON = { opcua: Radio, modbus: Cpu, mqtt: Network };
const inputCls = "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600";
function deviceKey(d: DiscoveredDevice): string { return `${d.ip}:${d.port}:${d.slaveId}`; }

export default function DiscoveryWizardModal({ onClose, onProvisioned }: { onClose: () => void; onProvisioned: () => void }) {
  const { addToast } = useToast();
  const [step, setStep] = useState<Step>(1);
  const [protocol, setProtocol] = useState("ModbusTcp");
  const [startIp, setStartIp] = useState("172.18.0.1");
  const [endIp, setEndIp] = useState("172.18.0.10");
  const [port, setPort] = useState(502);
  const [slaveStart, setSlaveStart] = useState(1);
  const [slaveEnd, setSlaveEnd] = useState(3);
  const [timeoutMs, setTimeoutMs] = useState(700);
  const [scanned, setScanned] = useState(0);
  const [durationMs, setDurationMs] = useState(0);
  const [devices, setDevices] = useState<DiscoveredDevice[]>([]);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [prefix, setPrefix] = useState("");
  const [provisioning, setProvisioning] = useState(false);
  const [createdIds, setCreatedIds] = useState<string[]>([]);
  const [reports, setReports] = useState<Record<string, CommissioningReport>>({});

  const pk = protoKey(protocol);
  const selectedDevices = useMemo(() => devices.filter((d) => selected.has(deviceKey(d))), [devices, selected]);

  const runScan = async () => {
    setStep(2);
    setDevices([]);
    setSelected(new Set());
    try {
      const res = await discoverDevices({ protocol, startIp: startIp.trim(), endIp: endIp.trim() || undefined, port, slaveIdStart: slaveStart, slaveIdEnd: slaveEnd, timeoutMs });
      if (res.error) throw new Error(res.error);
      setScanned(res.scannedHosts);
      setDurationMs(res.durationMs);
      setDevices(res.devices);
      setSelected(new Set(res.devices.map(deviceKey)));
      setStep(3);
    } catch (e) {
      addToast("error", "Scan failed", e instanceof Error ? e.message : "Error");
      setStep(1);
    }
  };

  const provision = async () => {
    setProvisioning(true);
    const ids: string[] = [];
    let fail = 0;
    const slug = prefix.trim().replace(/[^A-Za-z0-9_-]/g, "");
    for (const d of selectedDevices) {
      const base = (slug || protoKey(d.protocol)).replace(/^-+|-+$/g, "");
      const id = `${base}-${d.ip.replace(/\./g, "_")}${d.slaveId ? `-u${d.slaveId}` : ""}`.toLowerCase();
      try {
        const created = await createAdapter({ id, name: `${prefix.trim()}${d.serverName || d.ip}`, protocol: d.protocol, host: d.ip, port: d.port, slaveId: d.slaveId || 1, pollingIntervalMs: 1000, enabled: true, securityPolicy: "None", authMode: "Anonymous", topicFilter: pk === "mqtt" ? "#" : "" });
        ids.push(created.id);
      } catch { fail++; }
    }
    setProvisioning(false);
    setCreatedIds(ids);
    setReports({});
    if (ids.length > 0) {
      addToast("success", "Devices provisioned", `${ids.length} adapter instance(s) created. Verifying live operation…`);
      setStep(4);
    }
    if (fail > 0) addToast("warning", "Some devices skipped", `${fail} could not be created.`);
  };

  useEffect(() => {
    if (step !== 4 || createdIds.length === 0) return;
    let cancelled = false;
    const refresh = async () => {
      const entries = await Promise.all(createdIds.map(async (id) => {
        try { return [id, await getAdapterCommissioning(id)] as const; }
        catch { return null; }
      }));
      if (!cancelled) setReports(Object.fromEntries(entries.filter((x): x is readonly [string, CommissioningReport] => x !== null)));
    };
    void refresh();
    const iv = setInterval(() => void refresh(), 2000);
    return () => { cancelled = true; clearInterval(iv); };
  }, [step, createdIds]);

  const allReady = createdIds.length > 0 && createdIds.every((id) => reports[id]?.ready);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-2xl max-h-[90vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800 sticky top-0 bg-gray-900">
          <h3 className="text-sm font-semibold text-white flex items-center gap-2"><Search size={15} className="text-industrial-400" /> Commission Devices</h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white"><X size={16} /></button>
        </div>
        <div className="px-4 pt-3 flex items-center gap-2 text-[11px] flex-wrap">
          {[[1,"Protocol & Range"],[2,"Scanning"],[3,"Provision"],[4,"Verify Live Data"]].map(([n,label]) => (
            <div key={n} className="flex items-center gap-2">
              <span className={`w-5 h-5 rounded-full flex items-center justify-center font-semibold ${step >= Number(n) ? "bg-industrial-600 text-white" : "bg-gray-800 text-gray-500"}`}>{n}</span>
              <span className={step >= Number(n) ? "text-gray-200" : "text-gray-600"}>{label}</span>
              {Number(n) < 4 && <span className="w-4 h-px bg-gray-700" />}
            </div>
          ))}
        </div>
        <div className="p-4">
          {step === 1 && <div className="space-y-3">
            <Field label="Protocol"><select className={inputCls} value={protocol} onChange={(e) => { setProtocol(e.target.value); setPort(defaultPort(e.target.value)); }}>{ADAPTER_PROTOCOLS.map((p) => <option key={p.value} value={p.value}>{p.label}</option>)}</select></Field>
            <div className="grid grid-cols-2 gap-3"><Field label="Start IP"><input className={`${inputCls} font-mono text-xs`} value={startIp} onChange={(e)=>setStartIp(e.target.value)} /></Field><Field label="End IP"><input className={`${inputCls} font-mono text-xs`} value={endIp} onChange={(e)=>setEndIp(e.target.value)} /></Field></div>
            <div className="grid grid-cols-2 gap-3"><Field label="Port"><input type="number" className={inputCls} value={port} onChange={(e)=>setPort(Number(e.target.value))} /></Field><Field label="Probe Timeout (ms)"><input type="number" className={inputCls} value={timeoutMs} onChange={(e)=>setTimeoutMs(Number(e.target.value))} /></Field></div>
            {pk === "modbus" && <div className="grid grid-cols-2 gap-3"><Field label="Slave ID Start"><input type="number" className={inputCls} value={slaveStart} onChange={(e)=>setSlaveStart(Number(e.target.value))} /></Field><Field label="Slave ID End"><input type="number" className={inputCls} value={slaveEnd} onChange={(e)=>setSlaveEnd(Number(e.target.value))} /></Field></div>}
            <div className="flex justify-end gap-2"><button onClick={onClose} className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300">Cancel</button><button onClick={runScan} disabled={!startIp.trim()} className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white disabled:opacity-50"><Search size={13}/> Start Scan</button></div>
          </div>}

          {step === 2 && <div className="py-10 flex flex-col items-center gap-4 text-center"><Radar size={48} className="text-industrial-500 animate-spin" style={{animationDuration:"2.5s"}}/><div><div className="text-white text-sm font-medium">Scanning {protocol} devices…</div><div className="text-xs text-gray-500 mt-1 font-mono">{startIp} → {endIp || startIp} · port {port}</div></div><Loader2 size={14} className="animate-spin text-gray-500"/></div>}

          {step === 3 && <div className="space-y-3">
            <div className="text-xs text-gray-400">Found <span className="text-green-400 font-semibold">{devices.length}</span> device(s) · {scanned} hosts · {durationMs} ms</div>
            <div className="max-h-64 overflow-y-auto rounded-lg border border-gray-800 divide-y divide-gray-800">
              {devices.map((d) => { const Icon=PROTO_ICON[protoKey(d.protocol)]; const checked=selected.has(deviceKey(d)); return <label key={deviceKey(d)} className="flex items-center gap-3 px-3 py-2 hover:bg-gray-800/40 cursor-pointer"><input type="checkbox" checked={checked} onChange={()=>setSelected((prev)=>{const next=new Set(prev); const k=deviceKey(d); if (next.has(k)) next.delete(k); else next.add(k); return next;})}/><Icon size={15} className="text-industrial-300"/><div className="flex-1"><div className="text-sm text-gray-100 font-mono">{d.ip}:{d.port}{d.slaveId ? ` · unit ${d.slaveId}` : ""}</div><div className="text-[11px] text-gray-500">{d.serverName}</div></div><CheckCircle2 size={13} className="text-green-400"/></label>; })}
            </div>
            {devices.length > 0 && <Field label="Name Prefix (optional)"><input className={inputCls} value={prefix} onChange={(e)=>setPrefix(e.target.value)} placeholder="PowerMeter_" /></Field>}
            <div className="flex justify-between"><button onClick={()=>setStep(1)} className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300">Back</button><button onClick={provision} disabled={provisioning || selectedDevices.length===0} className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white disabled:opacity-50">{provisioning && <Loader2 size={12} className="animate-spin"/>} Add & Verify ({selectedDevices.length})</button></div>
          </div>}

          {step === 4 && <div className="space-y-3">
            <div className="rounded border border-gray-800 bg-gray-950/50 p-3 text-xs text-gray-400">Commissioning is complete only after configuration, runtime health, tag binding and fresh Good-quality telemetry all pass.</div>
            {createdIds.map((id) => { const r=reports[id]; return <div key={id} className="rounded-lg border border-gray-800 p-3"><div className="flex items-center justify-between mb-2"><span className="font-mono text-xs text-gray-200">{id}</span><span className={`text-xs font-semibold ${r?.ready ? "text-green-400" : "text-amber-400"}`}>{r ? `${r.scorePercent}% ${r.ready ? "Ready" : "Verifying"}` : "Checking…"}</span></div>{r ? <div className="space-y-1.5">{r.checks.map((c)=><div key={c.id} className="flex gap-2 text-xs">{c.passed ? <CheckCircle2 size={13} className="text-green-400 mt-0.5 shrink-0"/> : <XCircle size={13} className="text-amber-400 mt-0.5 shrink-0"/>}<div><div className="text-gray-200">{c.label}</div><div className="text-gray-500">{c.detail}</div></div></div>)}</div> : <Loader2 size={14} className="animate-spin text-gray-500"/>}</div>; })}
            <div className="flex justify-end"><button onClick={onProvisioned} disabled={!allReady} className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white disabled:opacity-40">Finish Commissioning</button></div>
          </div>}
        </div>
      </div>
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return <label className="block text-sm"><span className="text-gray-400 text-xs">{label}</span><div className="mt-1">{children}</div></label>;
}
