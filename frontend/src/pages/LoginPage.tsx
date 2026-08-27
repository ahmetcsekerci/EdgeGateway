import { useState, type FormEvent } from "react";
import { useNavigate, useLocation, Navigate } from "react-router-dom";
import { Activity, Lock, User, Loader2, AlertTriangle } from "lucide-react";
import { useAuth } from "@/auth/AuthContext";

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
    <div className="min-h-screen flex items-center justify-center bg-gray-950 px-4">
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

        <p className="text-center text-[11px] text-gray-600 mt-4">
          Roles: Admin · Supervisor · Operator · Viewer
        </p>
      </div>
    </div>
  );
}
