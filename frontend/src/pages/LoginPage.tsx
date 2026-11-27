import { useEffect, useState, type FormEvent } from "react";
import { useNavigate, useLocation, Navigate } from "react-router-dom";
import { Activity, Lock, User, Loader2, AlertTriangle, Copy, Check } from "lucide-react";
import { useAuth } from "@/auth/AuthContext";
import { getDemoCredentials, type DemoCredentials } from "@/api/client";

interface LocationState {
  from?: { pathname: string };
}

export default function LoginPage() {
  const { user, ready, login } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();

  const [username, setUsername] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [demo, setDemo] = useState<DemoCredentials>();
  const [copied, setCopied] = useState<string | null>(null);
  const [copyError, setCopyError] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    void getDemoCredentials(controller.signal).then((credentials) => {
      if (!controller.signal.aborted) setDemo(credentials);
    }).catch(() => { /* Sign-in remains available when demo access is unavailable. */ });
    return () => controller.abort();
  }, []);

  useEffect(() => {
    if (!copied) return;
    const timer = window.setTimeout(() => setCopied(null), 2000);
    return () => window.clearTimeout(timer);
  }, [copied]);

  const copyCredential = async (label: string, value: string) => {
    setCopyError(false);
    try {
      await navigator.clipboard.writeText(value);
      setCopied(label);
    } catch {
      setCopyError(true);
    }
  };

  const from = (location.state as LocationState | null)?.from?.pathname ?? "/app";

  // Zaten oturum açıksa doğrudan uygulamaya gönder.
  if (ready && user) {
    return <Navigate to={from} replace />;
  }

  const onSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setSubmitting(true);
    try {
      await login(username.trim(), password);
      navigate(from, { replace: true });
    } catch (err) {
      setError(
        err instanceof Error && /401|unauth/i.test(err.message)
          ? "Kullanıcı adı veya parola hatalı."
          : err instanceof Error
            ? err.message
            : "Giriş başarısız.",
      );
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div className="min-h-screen flex items-center justify-center bg-gray-950 px-4 py-10">
      <div className="w-full max-w-sm">
        {/* Brand */}
        <div className="flex flex-col items-center mb-8">
          <div className="flex h-14 w-14 items-center justify-center rounded-2xl bg-industrial-600/15 border border-industrial-600/30 mb-3">
            <Activity size={26} className="text-industrial-500" />
          </div>
          <h1 className="text-xl font-semibold text-white tracking-tight">
            EdgeGateway
          </h1>
          <p className="text-xs text-gray-500 mt-1">
            Industrial IIoT Control Platform
          </p>
        </div>

        <form
          onSubmit={onSubmit}
          className="bg-gray-900 border border-gray-800 rounded-xl p-6 space-y-4 shadow-2xl"
        >
          <h2 className="text-sm font-semibold text-gray-200">Sign in</h2>

          {error && (
            <div
              role="alert"
              className="flex items-center gap-2 px-3 py-2 rounded bg-red-900/30 border border-red-800 text-red-300 text-xs"
            >
              <AlertTriangle size={13} className="shrink-0" />
              {error}
            </div>
          )}

          <label className="block">
            <span className="text-xs text-gray-400">Username</span>
            <div className="relative mt-1">
              <User
                size={14}
                className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
              />
              <input
                type="text"
                autoComplete="username"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                required
                autoFocus
                className="w-full pl-8 pr-3 py-2 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
              />
            </div>
          </label>

          <label className="block">
            <span className="text-xs text-gray-400">Password</span>
            <div className="relative mt-1">
              <Lock
                size={14}
                className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-500"
              />
              <input
                type="password"
                autoComplete="current-password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                required
                className="w-full pl-8 pr-3 py-2 rounded bg-gray-950 border border-gray-700 text-sm text-gray-200 focus:outline-none focus:border-industrial-600"
              />
            </div>
          </label>

          <button
            type="submit"
            disabled={submitting}
            className="w-full flex items-center justify-center gap-2 px-4 py-2 rounded bg-industrial-600 text-white text-sm font-medium hover:bg-industrial-500 disabled:opacity-50"
          >
            {submitting && <Loader2 size={14} className="animate-spin" />}
            Sign in
          </button>
        </form>

        {demo && (
          <section
            aria-labelledby="demo-credentials-title"
            className="mt-4 rounded-xl border border-industrial-600/30 bg-gray-900 p-6 shadow-xl"
          >
            <h2 id="demo-credentials-title" className="text-sm font-semibold text-gray-200">
              Demo credentials
            </h2>
            <p className="mt-2 text-xs text-gray-400">
              Use this admin account to explore EdgeGateway.
            </p>
            <dl className="mt-4 space-y-4">
              {[
                { label: "Username", value: demo.username },
                { label: "Password", value: demo.password },
              ].map(({ label, value }) => (
                <div key={label} className="flex items-center justify-between gap-3">
                  <div className="min-w-0">
                    <dt className="text-xs text-gray-400">{label}</dt>
                    <dd className="mt-1 select-all break-all font-mono text-sm text-gray-100">
                      {value}
                    </dd>
                  </div>
                  <button
                    type="button"
                    aria-label={`Copy ${label.toLowerCase()}`}
                    onClick={() => void copyCredential(label, value)}
                    className="flex shrink-0 items-center gap-1.5 rounded border border-gray-700 px-2.5 py-1.5 text-xs text-gray-300 hover:border-industrial-600 hover:text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-industrial-500"
                  >
                    {copied === label ? <Check size={13} /> : <Copy size={13} />}
                    {copied === label ? "Copied" : "Copy"}
                  </button>
                </div>
              ))}
            </dl>
            <p role="status" className="sr-only">{copied ? `${copied} copied` : ""}</p>
            {copyError && (
              <p role="status" className="mt-3 text-xs text-amber-300">
                Copy is unavailable. Select the credentials to copy them manually.
              </p>
            )}
            <button
              type="button"
              disabled={submitting}
              onClick={() => {
                setUsername(demo.username);
                setPassword(demo.password);
                setError(null);
              }}
              className="mt-5 w-full rounded border border-industrial-600/40 bg-industrial-600/10 px-3 py-2 text-xs font-medium text-industrial-400 hover:bg-industrial-600/20 disabled:opacity-50"
            >
              Use demo credentials
            </button>
          </section>
        )}

        <p className="text-center text-[11px] text-gray-600 mt-4">
          Roles: Admin · Supervisor · Operator · Viewer
        </p>
      </div>
    </div>
  );
}
