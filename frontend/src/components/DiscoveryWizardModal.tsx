// =====================================================
// EdgeGateway — Device Discovery Wizard (3-step)
//   1) Protocol & IP range input
//   2) Live scanning animation
//   3) Results checklist + bulk provisioning
// =====================================================

import { useMemo, useState } from "react";
import {
  X,
  Search,
  Loader2,
  Radar,
  CheckCircle2,
  Cpu,
  Radio,
  Network,
} from "lucide-react";
import {
  discoverDevices,
  createAdapter,
  ADAPTER_PROTOCOLS,
  type DiscoveredDevice,
} from "@/api/adapters";
import { useToast } from "@/toast/ToastContext";

type Step = 1 | 2 | 3;

function defaultPort(proto: string): number {
  const s = proto.toLowerCase();
  return s.includes("opc") ? 50000 : s.includes("modbus") ? 502 : 1883;
}
function protoKey(p: string): "opcua" | "modbus" | "mqtt" {
  const s = p.toLowerCase();
  return s.includes("opc") ? "opcua" : s.includes("modbus") ? "modbus" : "mqtt";
}
const PROTO_ICON = { opcua: Radio, modbus: Cpu, mqtt: Network };

function deviceKey(d: DiscoveredDevice): string {
  return `${d.ip}:${d.port}:${d.slaveId}`;
}

export default function DiscoveryWizardModal({
  onClose,
  onProvisioned,
}: {
  onClose: () => void;
  onProvisioned: () => void;
}) {
  const { addToast } = useToast();
  const [step, setStep] = useState<Step>(1);

  // Step 1 inputs
  const [protocol, setProtocol] = useState("ModbusTcp");
  const [startIp, setStartIp] = useState("172.18.0.1");
  const [endIp, setEndIp] = useState("172.18.0.10");
  const [port, setPort] = useState(502);
  const [slaveStart, setSlaveStart] = useState(1);
  const [slaveEnd, setSlaveEnd] = useState(3);
  const [timeoutMs, setTimeoutMs] = useState(700);

  // Step 2/3 state
  const [scanned, setScanned] = useState(0);
  const [durationMs, setDurationMs] = useState(0);
  const [devices, setDevices] = useState<DiscoveredDevice[]>([]);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [prefix, setPrefix] = useState("");
  const [provisioning, setProvisioning] = useState(false);

  const pk = protoKey(protocol);

  const changeProtocol = (p: string) => {
    setProtocol(p);
    setPort(defaultPort(p));
  };

  const runScan = async () => {
    setStep(2);
    setDevices([]);
    setSelected(new Set());
    try {
      const res = await discoverDevices({
        protocol,
        startIp: startIp.trim(),
        endIp: endIp.trim() || undefined,
        port,
        slaveIdStart: slaveStart,
        slaveIdEnd: slaveEnd,
        timeoutMs,
      });
      if (res.error) {
        addToast("error", "Scan failed", res.error);
        setStep(1);
        return;
      }
      setScanned(res.scannedHosts);
      setDurationMs(res.durationMs);
      setDevices(res.devices);
      setSelected(new Set(res.devices.map(deviceKey))); // pre-select all
      setStep(3);
    } catch (e) {
      addToast("error", "Scan failed", e instanceof Error ? e.message : "Error");
      setStep(1);
    }
  };

  const toggle = (d: DiscoveredDevice) =>
    setSelected((prev) => {
      const next = new Set(prev);
      const k = deviceKey(d);
      if (next.has(k)) next.delete(k);
      else next.add(k);
      return next;
    });

  const selectedDevices = useMemo(
    () => devices.filter((d) => selected.has(deviceKey(d))),
    [devices, selected],
  );

  const provision = async () => {
    setProvisioning(true);
    const slug = prefix.trim().replace(/[^A-Za-z0-9_-]/g, "");
    let ok = 0;
    let fail = 0;
    for (const d of selectedDevices) {
      const base = (slug || protoKey(d.protocol)).replace(/^-+|-+$/g, "");
      const ipTail = d.ip.replace(/\./g, "_");
      const id = `${base}-${ipTail}${d.slaveId ? `-u${d.slaveId}` : ""}`.toLowerCase();
      try {
        await createAdapter({
          id,
          name: `${prefix.trim()}${d.serverName || d.ip}`,
          protocol: d.protocol,
          host: d.ip,
          port: d.port,
          slaveId: d.slaveId || 1,
          pollingIntervalMs: 1000,
          enabled: true,
          securityPolicy: "None",
          authMode: "Anonymous",
          topicFilter: pk === "mqtt" ? "#" : "",
        });
        ok++;
      } catch {
        fail++;
      }
    }
    setProvisioning(false);
    if (ok > 0) {
      addToast("success", "Devices provisioned", `${ok} adapter instance(s) created and started.`);
    }
    if (fail > 0) {
      addToast("warning", "Some devices skipped", `${fail} could not be created (duplicate id?).`);
    }
    onProvisioned();
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4">
      <div className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-2xl max-h-[90vh] overflow-y-auto">
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800 sticky top-0 bg-gray-900">
          <h3 className="text-sm font-semibold text-white flex items-center gap-2">
            <Search size={15} className="text-industrial-400" /> Discover Devices
          </h3>
          <button onClick={onClose} className="text-gray-500 hover:text-white">
            <X size={16} />
          </button>
        </div>

        {/* Stepper */}
        <div className="px-4 pt-3 flex items-center gap-2 text-[11px]">
          {[
            [1, "Protocol & Range"],
            [2, "Scanning"],
            [3, "Results"],
          ].map(([n, label]) => (
            <div key={n as number} className="flex items-center gap-2">
              <span
                className={`w-5 h-5 rounded-full flex items-center justify-center font-semibold ${
                  step >= (n as number) ? "bg-industrial-600 text-white" : "bg-gray-800 text-gray-500"
                }`}
              >
                {n}
              </span>
              <span className={step >= (n as number) ? "text-gray-200" : "text-gray-600"}>{label}</span>
              {(n as number) < 3 && <span className="w-6 h-px bg-gray-700" />}
            </div>
          ))}
        </div>

        <div className="p-4">
          {step === 1 && (
            <Step1
              protocol={protocol}
              onProtocol={changeProtocol}
              startIp={startIp}
              setStartIp={setStartIp}
              endIp={endIp}
              setEndIp={setEndIp}
              port={port}
              setPort={setPort}
              slaveStart={slaveStart}
              setSlaveStart={setSlaveStart}
              slaveEnd={slaveEnd}
              setSlaveEnd={setSlaveEnd}
              timeoutMs={timeoutMs}
              setTimeoutMs={setTimeoutMs}
              onScan={runScan}
              onClose={onClose}
            />
          )}

          {step === 2 && <ScanningAnimation protocol={protocol} startIp={startIp} endIp={endIp} port={port} />}

          {step === 3 && (
            <Step3
              devices={devices}
              selected={selected}
              onToggle={toggle}
              onSelectAll={() => setSelected(new Set(devices.map(deviceKey)))}
              onSelectNone={() => setSelected(new Set())}
              prefix={prefix}
              setPrefix={setPrefix}
              scanned={scanned}
              durationMs={durationMs}
              provisioning={provisioning}
              onBack={() => setStep(1)}
              onProvision={provision}
              selectedCount={selectedDevices.length}
            />
          )}
        </div>
      </div>
    </div>
  );
}

// ─────────────────────────── Step 1

function Step1(props: {
  protocol: string;
  onProtocol: (p: string) => void;
  startIp: string;
  setStartIp: (v: string) => void;
  endIp: string;
  setEndIp: (v: string) => void;
  port: number;
  setPort: (v: number) => void;
  slaveStart: number;
  setSlaveStart: (v: number) => void;
  slaveEnd: number;
  setSlaveEnd: (v: number) => void;
  timeoutMs: number;
  setTimeoutMs: (v: number) => void;
  onScan: () => void;
  onClose: () => void;
}) {
  const pk = protoKey(props.protocol);
  return (
    <div className="space-y-3">
      <Field label="Protocol">
        <select className={inputCls} value={props.protocol} onChange={(e) => props.onProtocol(e.target.value)}>
          {ADAPTER_PROTOCOLS.map((p) => (
            <option key={p.value} value={p.value}>
              {p.label}
            </option>
          ))}
        </select>
      </Field>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Start IP">
          <input className={`${inputCls} font-mono text-xs`} value={props.startIp} onChange={(e) => props.setStartIp(e.target.value)} placeholder="10.0.0.1" />
        </Field>
        <Field label="End IP (range)">
          <input className={`${inputCls} font-mono text-xs`} value={props.endIp} onChange={(e) => props.setEndIp(e.target.value)} placeholder="10.0.0.20" />
        </Field>
      </div>
      <div className="grid grid-cols-2 gap-3">
        <Field label="Port">
          <input type="number" className={inputCls} value={props.port} onChange={(e) => props.setPort(Number(e.target.value))} />
        </Field>
        <Field label="Probe Timeout (ms)">
          <input type="number" className={inputCls} value={props.timeoutMs} onChange={(e) => props.setTimeoutMs(Number(e.target.value))} />
        </Field>
      </div>
      {pk === "modbus" && (
        <div className="grid grid-cols-2 gap-3">
          <Field label="Slave ID Start">
            <input type="number" className={inputCls} value={props.slaveStart} onChange={(e) => props.setSlaveStart(Number(e.target.value))} />
          </Field>
          <Field label="Slave ID End">
            <input type="number" className={inputCls} value={props.slaveEnd} onChange={(e) => props.setSlaveEnd(Number(e.target.value))} />
          </Field>
        </div>
      )}
      <div className="flex justify-end gap-2 pt-1">
        <button onClick={props.onClose} className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700">
          Cancel
        </button>
        <button
          onClick={props.onScan}
          disabled={!props.startIp.trim()}
          className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
        >
          <Search size={13} /> Start Scan
        </button>
      </div>
    </div>
  );
}

// ─────────────────────────── Step 2

function ScanningAnimation({
  protocol,
  startIp,
  endIp,
  port,
}: {
  protocol: string;
  startIp: string;
  endIp: string;
  port: number;
}) {
  return (
    <div className="py-10 flex flex-col items-center justify-center gap-4 text-center">
      <div className="relative">
        <Radar size={48} className="text-industrial-500 animate-spin" style={{ animationDuration: "2.5s" }} />
      </div>
      <div>
        <div className="text-white text-sm font-medium">
          Scanning {protocol} devices…
        </div>
        <div className="text-xs text-gray-500 mt-1 font-mono">
          {startIp} → {endIp || startIp} · port {port}
        </div>
      </div>
      <div className="w-64 h-1.5 rounded-full bg-gray-800 overflow-hidden">
        <div className="h-full bg-industrial-500 animate-pulse" style={{ width: "70%" }} />
      </div>
      <div className="flex items-center gap-2 text-xs text-gray-500">
        <Loader2 size={13} className="animate-spin" /> Probing hosts in parallel…
      </div>
    </div>
  );
}

// ─────────────────────────── Step 3

function Step3(props: {
  devices: DiscoveredDevice[];
  selected: Set<string>;
  onToggle: (d: DiscoveredDevice) => void;
  onSelectAll: () => void;
  onSelectNone: () => void;
  prefix: string;
  setPrefix: (v: string) => void;
  scanned: number;
  durationMs: number;
  provisioning: boolean;
  onBack: () => void;
  onProvision: () => void;
  selectedCount: number;
}) {
  const { devices } = props;
  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between text-xs">
        <span className="text-gray-400">
          Found <span className="text-green-400 font-semibold">{devices.length}</span> device(s) ·{" "}
          {props.scanned} host(s) scanned · {props.durationMs} ms
        </span>
        {devices.length > 0 && (
          <div className="flex gap-2">
            <button onClick={props.onSelectAll} className="text-gray-500 hover:text-gray-300">
              Select all
            </button>
            <span className="text-gray-700">·</span>
            <button onClick={props.onSelectNone} className="text-gray-500 hover:text-gray-300">
              None
            </button>
          </div>
        )}
      </div>

      {devices.length === 0 ? (
        <div className="py-8 text-center text-gray-500 text-sm">
          No online devices found in this range. Try a wider range or check the port.
        </div>
      ) : (
        <div className="max-h-64 overflow-y-auto rounded-lg border border-gray-800 divide-y divide-gray-800">
          {devices.map((d) => {
            const Icon = PROTO_ICON[protoKey(d.protocol)];
            const checked = props.selected.has(deviceKey(d));
            return (
              <label
                key={deviceKey(d)}
                className="flex items-center gap-3 px-3 py-2 hover:bg-gray-800/40 cursor-pointer"
              >
                <input
                  type="checkbox"
                  checked={checked}
                  onChange={() => props.onToggle(d)}
                  className="rounded bg-gray-800 border-gray-600"
                />
                <Icon size={15} className="text-industrial-300 shrink-0" />
                <div className="min-w-0 flex-1">
                  <div className="text-sm text-gray-100 flex items-center gap-2">
                    <span className="font-mono text-xs">
                      {d.ip}:{d.port}
                      {d.slaveId ? ` · unit ${d.slaveId}` : ""}
                    </span>
                    <span className="inline-flex items-center gap-1 text-[10px] px-1.5 py-0.5 rounded-full bg-green-900/40 text-green-400 border border-green-800">
                      <CheckCircle2 size={9} /> Online
                    </span>
                  </div>
                  <div className="text-[11px] text-gray-500 truncate">{d.serverName}</div>
                </div>
                <span className="text-[10px] text-gray-600 shrink-0">{d.responseTimeMs} ms</span>
              </label>
            );
          })}
        </div>
      )}

      {devices.length > 0 && (
        <Field label="Name Prefix (optional)">
          <input
            className={inputCls}
            value={props.prefix}
            onChange={(e) => props.setPrefix(e.target.value)}
            placeholder="PowerMeter_"
          />
        </Field>
      )}

      <div className="flex justify-between gap-2 pt-1">
        <button onClick={props.onBack} className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700">
          Back
        </button>
        <button
          onClick={props.onProvision}
          disabled={props.provisioning || props.selectedCount === 0}
          className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
        >
          {props.provisioning && <Loader2 size={12} className="animate-spin" />}
          Add Selected Devices ({props.selectedCount})
        </button>
      </div>
    </div>
  );
}

// ─────────────────────────── primitives

const inputCls =
  "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 placeholder-gray-600 focus:outline-none focus:border-industrial-600";

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <div className="mt-1">{children}</div>
    </label>
  );
}
