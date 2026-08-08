import { useEffect, useState } from "react";
import { CheckSquare, Loader2, ShieldCheck } from "lucide-react";
import { getRuntimeConfig, updateRuntimeConfig } from "@/api/client";
import type { RuntimeConfig } from "@/api/types";

const ROLE_OPTIONS = ["supervisor", "admin"] as const;

/**
 * İş emri onay motoru ayarları (yalnızca Admin). Ayarlar RuntimeConfig'e yazılır
 * (/data/config.json). Onay AÇIKKEN Resolved/Closed'a geçiş PendingApproval'a
 * yönlenir ve yetkili roller onaylar/reddeder.
 */
export default function ApprovalSettingsCard() {
  const [config, setConfig] = useState<RuntimeConfig | null>(null);
  const [enabled, setEnabled] = useState(false);
  const [structure, setStructure] = useState("RoleBased");
  const [roles, setRoles] = useState<string[]>(["supervisor", "admin"]);
  const [saving, setSaving] = useState(false);
  const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);

  useEffect(() => {
    getRuntimeConfig()
      .then((c) => {
        setConfig(c);
        setEnabled(!!c.enableWorkOrderApproval);
        setStructure(c.approvalStructure || "RoleBased");
        setRoles(
          (c.approvalRoles || "supervisor,admin")
            .split(",")
            .map((r) => r.trim().toLowerCase())
            .filter(Boolean),
        );
      })
      .catch(() => setMsg({ ok: false, text: "Failed to load settings." }));
  }, []);

  const toggleRole = (r: string) =>
    setRoles((prev) =>
      prev.includes(r) ? prev.filter((x) => x !== r) : [...prev, r],
    );

  const save = async () => {
    if (!config) return;
    setSaving(true);
    setMsg(null);
    try {
      // Mevcut config'i koru; yalnızca onay alanlarını değiştir.
      await updateRuntimeConfig({
        ...config,
        enableWorkOrderApproval: enabled,
        approvalStructure: structure,
        approvalRoles: roles.join(","),
      });
      setMsg({ ok: true, text: "Approval settings saved." });
    } catch (e) {
      setMsg({
        ok: false,
        text: e instanceof Error ? e.message : "Save failed.",
      });
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="rounded-lg border border-gray-800 bg-gray-950/60 backdrop-blur">
      <div className="flex items-center gap-3 px-5 py-4 border-b border-gray-800">
        <ShieldCheck className="h-5 w-5 text-industrial-500" />
        <h2 className="text-base font-semibold text-gray-100">
          Work Order Approval Engine
        </h2>
      </div>

      <div className="p-5 space-y-4">
        {msg && (
          <div
            className={`px-3 py-2 rounded text-sm border ${
              msg.ok
                ? "bg-green-900/30 border-green-800 text-green-300"
                : "bg-red-900/30 border-red-800 text-red-300"
            }`}
          >
            {msg.text}
          </div>
        )}

        {/* Enable toggle */}
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm text-gray-200">
            Require approval before Resolve / Close
            <span className="block text-xs text-gray-500">
              When on, technicians request approval; authorized roles approve or reject.
            </span>
          </span>
          <button
            type="button"
            role="switch"
            aria-checked={enabled}
            onClick={() => setEnabled((v) => !v)}
            className={`relative w-11 h-6 rounded-full transition-colors shrink-0 ${
              enabled ? "bg-industrial-600" : "bg-gray-700"
            }`}
          >
            <span
              className={`absolute top-0.5 left-0.5 w-5 h-5 rounded-full bg-white transition-transform ${
                enabled ? "translate-x-5" : ""
              }`}
            />
          </button>
        </label>

        {enabled && (
          <>
            {/* Structure */}
            <div>
              <span className="text-xs text-gray-400">Approval Structure</span>
              <div className="mt-1.5 flex gap-4">
                {(["RoleBased", "ManagerBased"] as const).map((s) => (
                  <label
                    key={s}
                    className="flex items-center gap-2 text-sm text-gray-300"
                  >
                    <input
                      type="radio"
                      name="approval-structure"
                      checked={structure === s}
                      onChange={() => setStructure(s)}
                      className="accent-industrial-500"
                    />
                    {s === "RoleBased" ? "Role-based" : "Manager-based (Admin)"}
                  </label>
                ))}
              </div>
            </div>

            {/* Roles (RoleBased) */}
            {structure === "RoleBased" && (
              <div>
                <span className="text-xs text-gray-400">Approval Roles</span>
                <div className="mt-1.5 flex gap-4">
                  {ROLE_OPTIONS.map((r) => (
                    <label
                      key={r}
                      className="flex items-center gap-2 text-sm text-gray-300 capitalize"
                    >
                      <input
                        type="checkbox"
                        checked={roles.includes(r)}
                        onChange={() => toggleRole(r)}
                        className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
                      />
                      {r}
                    </label>
                  ))}
                </div>
              </div>
            )}
          </>
        )}

        <div className="flex justify-end pt-1">
          <button
            onClick={save}
            disabled={saving || !config}
            className="flex items-center gap-1.5 px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50"
          >
            {saving ? (
              <Loader2 size={12} className="animate-spin" />
            ) : (
              <CheckSquare size={13} />
            )}
            Save Approval Settings
          </button>
        </div>
      </div>
    </div>
  );
}
