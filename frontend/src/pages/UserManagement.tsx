import { useCallback, useEffect, useState } from "react";
import {
  UserPlus,
  Pencil,
  Trash2,
  X,
  Loader2,
  ShieldCheck,
  Power,
  PowerOff,
} from "lucide-react";
import {
  getUsers,
  createUser,
  updateUser,
  resetUserPassword,
  deleteUser,
  type UserDto,
} from "@/api/users";
import { useAuth, roleBadge, type RbacRole } from "@/auth/AuthContext";

const ROLES: RbacRole[] = ["admin", "supervisor", "operator", "viewer"];
const PASSWORD_MIN_LENGTH = 12;
const PASSWORD_MAX_LENGTH = 128;

function fmtDate(iso: string | null): string {
  if (!iso) return "—";
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? "—" : d.toLocaleString();
}

export default function UserManagement() {
  const { user: current, hasRole } = useAuth();
  const canManage = hasRole("admin");

  const [users, setUsers] = useState<UserDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [createOpen, setCreateOpen] = useState(false);
  const [editTarget, setEditTarget] = useState<UserDto | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<UserDto | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setUsers(await getUsers());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Failed to load users");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    load();
  }, [load]);

  useEffect(() => {
    if (!notice) return;
    const t = setTimeout(() => setNotice(null), 3000);
    return () => clearTimeout(t);
  }, [notice]);

  const toggleEnabled = async (u: UserDto) => {
    setBusyId(u.id);
    setError(null);
    try {
      await updateUser(u.id, {
        fullName: u.fullName,
        role: u.role,
        enabled: !u.enabled,
        email: u.email,
        phone: u.phone,
        managerId: u.managerId,
        receiveAlarmEmails: u.receiveAlarmEmails,
      });
      await load();
      setNotice(`${u.username} ${!u.enabled ? "enabled" : "disabled"}.`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Update failed");
    } finally {
      setBusyId(null);
    }
  };

  const confirmDelete = async () => {
    if (!deleteTarget) return;
    setBusyId(deleteTarget.id);
    try {
      await deleteUser(deleteTarget.id);
      setDeleteTarget(null);
      await load();
      setNotice("User deleted.");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Delete failed");
    } finally {
      setBusyId(null);
    }
  };

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between flex-wrap gap-3">
        <div className="flex items-center gap-2">
          <ShieldCheck size={18} className="text-industrial-500" />
          <h2 className="text-base font-semibold text-gray-100">User Management</h2>
          <span className="text-xs text-gray-500">({users.length})</span>
        </div>
        {canManage && (
          <button
            onClick={() => setCreateOpen(true)}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500"
          >
            <UserPlus size={14} /> New User
          </button>
        )}
      </div>

      {!canManage && (
        <div className="px-3 py-2 rounded bg-gray-800/60 border border-gray-700 text-gray-400 text-xs">
          Read-only view — user creation and editing require the Admin role.
        </div>
      )}

      {error && (
        <div role="alert" className="px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-sm">
          {error}
        </div>
      )}
      {notice && (
        <div role="status" className="px-3 py-2 rounded bg-emerald-900/30 border border-emerald-800 text-emerald-300 text-sm">
          {notice}
        </div>
      )}

      <div className="bg-gray-900 border border-gray-800 rounded-lg overflow-hidden">
        {loading ? (
          <div className="px-4 py-10 text-center text-gray-500 flex items-center justify-center gap-2">
            <Loader2 size={16} className="animate-spin" /> Loading…
          </div>
        ) : users.length === 0 ? (
          <div className="px-4 py-10 text-center text-gray-500 text-sm">No users.</div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="bg-gray-950 text-gray-400 text-left text-xs">
                <tr>
                  <th className="px-4 py-2 font-medium">Username</th>
                  <th className="px-4 py-2 font-medium">Full Name</th>
                  <th className="px-4 py-2 font-medium">Email</th>
                  <th className="px-4 py-2 font-medium">Role</th>
                  <th className="px-4 py-2 font-medium">Status</th>
                  <th className="px-4 py-2 font-medium">Last Login</th>
                  {canManage && <th className="px-4 py-2 font-medium w-28">Actions</th>}
                </tr>
              </thead>
              <tbody className="divide-y divide-gray-800">
                {users.map((u) => {
                  const badge = roleBadge(u.role);
                  return (
                    <tr key={u.id} className="hover:bg-gray-800/40">
                      <td className="px-4 py-2 text-white font-mono text-xs">
                        {u.username}
                        {current?.username === u.username && (
                          <span className="ml-1.5 text-[10px] text-industrial-400">(you)</span>
                        )}
                      </td>
                      <td className="px-4 py-2 text-gray-300">{u.fullName || "—"}</td>
                      <td className="px-4 py-2 text-gray-400 text-xs">
                        {u.email || <span className="text-gray-600">—</span>}
                        {!u.receiveAlarmEmails && u.email && (
                          <span className="ml-1.5 text-[10px] text-amber-500/80" title="Alarm emails muted">
                            (muted)
                          </span>
                        )}
                      </td>
                      <td className="px-4 py-2">
                        <span
                          className={`inline-block px-2 py-0.5 rounded-full text-xs border ${badge.className}`}
                        >
                          {badge.label}
                        </span>
                      </td>
                      <td className="px-4 py-2">
                        <span
                          className={`inline-flex items-center gap-1 text-xs ${
                            u.enabled ? "text-emerald-400" : "text-gray-500"
                          }`}
                        >
                          <span
                            className={`w-1.5 h-1.5 rounded-full ${
                              u.enabled ? "bg-emerald-400" : "bg-gray-600"
                            }`}
                          />
                          {u.enabled ? "Active" : "Disabled"}
                        </span>
                      </td>
                      <td className="px-4 py-2 text-gray-500 text-xs">{fmtDate(u.lastLogin)}</td>
                      {canManage && (
                        <td className="px-4 py-2">
                          <div className="flex gap-1">
                            <button
                              onClick={() => toggleEnabled(u)}
                              disabled={busyId === u.id}
                              title={u.enabled ? "Disable" : "Enable"}
                              className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-white disabled:opacity-40"
                            >
                              {u.enabled ? <PowerOff size={14} /> : <Power size={14} />}
                            </button>
                            <button
                              onClick={() => setEditTarget(u)}
                              title="Edit / role / password"
                              className="p-1 rounded hover:bg-gray-700 text-gray-400 hover:text-white"
                            >
                              <Pencil size={14} />
                            </button>
                            <button
                              onClick={() => setDeleteTarget(u)}
                              title="Delete"
                              className="p-1 rounded hover:bg-red-900/40 text-gray-400 hover:text-red-400"
                            >
                              <Trash2 size={14} />
                            </button>
                          </div>
                        </td>
                      )}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {createOpen && (
        <CreateUserModal
          users={users}
          onClose={() => setCreateOpen(false)}
          onSaved={async () => {
            setCreateOpen(false);
            await load();
            setNotice("User created.");
          }}
        />
      )}

      {editTarget && (
        <EditUserModal
          users={users}
          target={editTarget}
          onClose={() => setEditTarget(null)}
          onSaved={async () => {
            setEditTarget(null);
            await load();
            setNotice("User updated.");
          }}
        />
      )}

      {deleteTarget && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
          <div
            role="dialog"
            aria-modal="true"
            aria-labelledby="delete-user-dialog-title"
            className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-sm mx-4 p-6 text-center"
          >
            <Trash2 size={32} className="mx-auto text-red-400 mb-3" />
            <p id="delete-user-dialog-title" className="text-gray-200 text-sm mb-1">Delete user?</p>
            <p className="text-gray-500 text-xs font-mono mb-4">{deleteTarget.username}</p>
            <div className="flex justify-center gap-3">
              <button
                onClick={() => setDeleteTarget(null)}
                className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
              >
                Cancel
              </button>
              <button
                onClick={confirmDelete}
                disabled={busyId === deleteTarget.id}
                className="px-4 py-1.5 rounded text-xs bg-red-700 text-white hover:bg-red-600 disabled:opacity-50"
              >
                Delete
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

// ─────────────────────────────────────────── modals

function CreateUserModal({
  users,
  onClose,
  onSaved,
}: {
  users: UserDto[];
  onClose: () => void;
  onSaved: () => void;
}) {
  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [fullName, setFullName] = useState("");
  const [role, setRole] = useState<RbacRole>("viewer");
  const [email, setEmail] = useState("");
  const [phone, setPhone] = useState("");
  const [managerId, setManagerId] = useState<number | null>(null);
  const [receiveAlarmEmails, setReceiveAlarmEmails] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      await createUser({
        username: username.trim(),
        password,
        fullName: fullName.trim(),
        role,
        email: email.trim(),
        phone: phone.trim() || null,
        managerId,
        receiveAlarmEmails,
      });
      onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Create failed");
    } finally {
      setSaving(false);
    }
  };

  return (
    <ModalShell title="New User" onClose={onClose}>
      {error && <ErrorBox>{error}</ErrorBox>}
      <Field label="Username">
        <input className={inputCls} value={username} onChange={(e) => setUsername(e.target.value)} autoFocus />
      </Field>
      <Field label="Password">
        <input
          type="password"
          className={inputCls}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          autoComplete="new-password"
          minLength={PASSWORD_MIN_LENGTH}
          maxLength={PASSWORD_MAX_LENGTH}
          aria-describedby="create-user-password-help"
          aria-invalid={password.length > 0 && password.length < PASSWORD_MIN_LENGTH}
        />
        <PasswordHelp id="create-user-password-help" value={password} />
      </Field>
      <Field label="Full Name">
        <input className={inputCls} value={fullName} onChange={(e) => setFullName(e.target.value)} />
      </Field>
      <EmailField value={email} onChange={setEmail} />
      <Field label="Phone (optional)">
        <input className={inputCls} value={phone} placeholder="+90 5xx xxx xx xx"
          onChange={(e) => setPhone(e.target.value)} />
      </Field>
      <Field label="Role">
        <RoleSelect value={role} onChange={setRole} />
      </Field>
      <Field label="Manager (optional)">
        <ManagerSelect users={users} value={managerId} onChange={setManagerId} />
      </Field>
      <NotifyToggle checked={receiveAlarmEmails} onChange={setReceiveAlarmEmails} />
      <ModalActions
        onClose={onClose}
        onSave={save}
        saving={saving}
        disabled={
          !username.trim() ||
          password.length < PASSWORD_MIN_LENGTH ||
          password.length > PASSWORD_MAX_LENGTH ||
          !isValidEmail(email)
        }
      />
    </ModalShell>
  );
}

function EditUserModal({
  users,
  target,
  onClose,
  onSaved,
}: {
  users: UserDto[];
  target: UserDto;
  onClose: () => void;
  onSaved: () => void;
}) {
  const [fullName, setFullName] = useState(target.fullName);
  const [role, setRole] = useState<RbacRole>(target.role);
  const [enabled, setEnabled] = useState(target.enabled);
  const [email, setEmail] = useState(target.email ?? "");
  const [phone, setPhone] = useState(target.phone ?? "");
  const [managerId, setManagerId] = useState<number | null>(target.managerId);
  const [receiveAlarmEmails, setReceiveAlarmEmails] = useState(target.receiveAlarmEmails);
  const [newPassword, setNewPassword] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      await updateUser(target.id, {
        fullName: fullName.trim(),
        role,
        enabled,
        email: email.trim(),
        phone: phone.trim() || null,
        managerId,
        receiveAlarmEmails,
      });
      if (newPassword) {
        await resetUserPassword(target.id, newPassword);
      }
      onSaved();
    } catch (e) {
      setError(e instanceof Error ? e.message : "Update failed");
    } finally {
      setSaving(false);
    }
  };

  return (
    <ModalShell title={`Edit — ${target.username}`} onClose={onClose}>
      {error && <ErrorBox>{error}</ErrorBox>}
      <Field label="Full Name">
        <input className={inputCls} value={fullName} onChange={(e) => setFullName(e.target.value)} />
      </Field>
      <EmailField value={email} onChange={setEmail} />
      <Field label="Phone (optional)">
        <input className={inputCls} value={phone} placeholder="+90 5xx xxx xx xx"
          onChange={(e) => setPhone(e.target.value)} />
      </Field>
      <Field label="Role">
        <RoleSelect value={role} onChange={setRole} />
      </Field>
      <Field label="Manager (optional)">
        <ManagerSelect users={users} value={managerId} onChange={setManagerId} excludeId={target.id} />
      </Field>
      <NotifyToggle checked={receiveAlarmEmails} onChange={setReceiveAlarmEmails} />
      <label className="flex items-center gap-2 text-sm text-gray-300">
        <input
          type="checkbox"
          checked={enabled}
          onChange={(e) => setEnabled(e.target.checked)}
          className="rounded bg-gray-800 border-gray-600"
        />
        Account enabled
      </label>
      <Field label="Reset Password (leave blank to keep)">
        <input
          type="password"
          className={inputCls}
          value={newPassword}
          onChange={(e) => setNewPassword(e.target.value)}
          autoComplete="new-password"
          placeholder="••••••"
          minLength={PASSWORD_MIN_LENGTH}
          maxLength={PASSWORD_MAX_LENGTH}
          aria-describedby="reset-user-password-help"
          aria-invalid={newPassword.length > 0 && newPassword.length < PASSWORD_MIN_LENGTH}
        />
        <PasswordHelp id="reset-user-password-help" value={newPassword} optional />
      </Field>
      <ModalActions
        onClose={onClose}
        onSave={save}
        saving={saving}
        disabled={
          !isValidEmail(email) ||
          (newPassword.length > 0 &&
            (newPassword.length < PASSWORD_MIN_LENGTH || newPassword.length > PASSWORD_MAX_LENGTH))
        }
      />
    </ModalShell>
  );
}

// ─────────────────────────────────────────── shared bits

const inputCls =
  "w-full px-3 py-1.5 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600";

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
function isValidEmail(v: string): boolean {
  return EMAIL_RE.test(v.trim());
}

function PasswordHelp({ id, value, optional = false }: { id: string; value: string; optional?: boolean }) {
  const invalid = value.length > 0 && value.length < PASSWORD_MIN_LENGTH;
  return (
    <p id={id} className={`mt-1 text-[10px] ${invalid ? "text-red-400" : "text-gray-500"}`}>
      {optional && value.length === 0
        ? `Leave blank to keep the current password; otherwise use ${PASSWORD_MIN_LENGTH}–${PASSWORD_MAX_LENGTH} characters.`
        : invalid
          ? `Password must contain ${PASSWORD_MIN_LENGTH}–${PASSWORD_MAX_LENGTH} characters.`
          : `${PASSWORD_MIN_LENGTH}–${PASSWORD_MAX_LENGTH} characters.`}
    </p>
  );
}

function EmailField({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  const invalid = value.length > 0 && !isValidEmail(value);
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">
        Email <span className="text-red-400">*</span>
      </span>
      <div className="mt-1">
        <input
          type="email"
          className={`${inputCls} ${invalid ? "border-red-700" : ""}`}
          value={value}
          placeholder="user@company.com"
          onChange={(e) => onChange(e.target.value)}
        />
        {invalid && <p className="text-[10px] text-red-400 mt-1">Enter a valid email address.</p>}
      </div>
    </label>
  );
}

function ManagerSelect({
  users,
  value,
  onChange,
  excludeId,
}: {
  users: UserDto[];
  value: number | null;
  onChange: (v: number | null) => void;
  excludeId?: number;
}) {
  // Kendini yönetici seçme döngüsünü önlemek için mevcut kullanıcı hariç tutulur.
  const options = users.filter((u) => u.enabled && u.id !== excludeId);
  return (
    <select
      value={value ?? ""}
      onChange={(e) => onChange(e.target.value ? Number(e.target.value) : null)}
      className={inputCls}
    >
      <option value="">— None (top level) —</option>
      {options.map((u) => (
        <option key={u.id} value={u.id}>
          {u.fullName || u.username} ({roleBadge(u.role).label})
        </option>
      ))}
    </select>
  );
}

function NotifyToggle({ checked, onChange }: { checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="flex items-center gap-2 text-sm text-gray-300">
      <input
        type="checkbox"
        checked={checked}
        onChange={(e) => onChange(e.target.checked)}
        className="rounded bg-gray-800 border-gray-600 accent-industrial-500"
      />
      Receive Alarm &amp; Work Order Emails
    </label>
  );
}

function RoleSelect({ value, onChange }: { value: RbacRole; onChange: (r: RbacRole) => void }) {
  return (
    <select
      value={value}
      onChange={(e) => onChange(e.target.value as RbacRole)}
      className={inputCls}
    >
      {ROLES.map((r) => (
        <option key={r} value={r}>
          {roleBadge(r).label}
        </option>
      ))}
    </select>
  );
}

function ModalShell({
  title,
  onClose,
  children,
}: {
  title: string;
  onClose: () => void;
  children: React.ReactNode;
}) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60">
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="user-management-dialog-title"
        className="bg-gray-900 border border-gray-700 rounded-lg w-full max-w-md mx-4"
      >
        <div className="flex items-center justify-between px-4 py-3 border-b border-gray-800">
          <h3 id="user-management-dialog-title" className="text-sm font-semibold text-white">{title}</h3>
          <button type="button" onClick={onClose} aria-label="Close dialog" className="text-gray-500 hover:text-white">
            <X size={16} />
          </button>
        </div>
        <div className="p-4 space-y-3">{children}</div>
      </div>
    </div>
  );
}

function ModalActions({
  onClose,
  onSave,
  saving,
  disabled,
}: {
  onClose: () => void;
  onSave: () => void;
  saving: boolean;
  disabled?: boolean;
}) {
  return (
    <div className="flex justify-end gap-2 pt-1">
      <button
        onClick={onClose}
        className="px-4 py-1.5 rounded text-xs bg-gray-800 text-gray-300 hover:bg-gray-700"
      >
        Cancel
      </button>
      <button
        onClick={onSave}
        disabled={saving || disabled}
        className="px-4 py-1.5 rounded text-xs bg-industrial-600 text-white hover:bg-industrial-500 disabled:opacity-50 flex items-center gap-1.5"
      >
        {saving && <Loader2 size={12} className="animate-spin" />}
        Save
      </button>
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block text-sm">
      <span className="text-gray-400 text-xs">{label}</span>
      <div className="mt-1">{children}</div>
    </label>
  );
}

function ErrorBox({ children }: { children: React.ReactNode }) {
  return (
    <div className="px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-xs">
      {children}
    </div>
  );
}
