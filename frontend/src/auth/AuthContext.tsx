import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ReactNode,
} from "react";
import { login as apiLogin, logout as apiLogout, setLogoutCallback } from "@/api/client";

export type RbacRole = "admin" | "supervisor" | "operator" | "viewer";

export const ROLE_LEVEL: Record<RbacRole, number> = {
  viewer: 0,
  operator: 100,
  supervisor: 200,
  admin: 300,
};

export interface AuthUser {
  username: string;
  fullName: string;
  role: RbacRole;
}

interface AuthState {
  user: AuthUser | null;
  /** İlk token çözümü tamamlandı mı (yönlendirme kararı için). */
  ready: boolean;
  login: (username: string, password: string) => Promise<void>;
  logout: () => void;
  /** Aktif kullanıcının rolü en az verilen seviyede mi? */
  hasRole: (min: RbacRole) => boolean;
}

const TOKEN_KEY = "edgegateway_token";

function normalizeRole(role: unknown): RbacRole {
  const r = String(role ?? "").toLowerCase();
  return r === "admin" || r === "supervisor" || r === "operator" || r === "viewer"
    ? (r as RbacRole)
    : "viewer";
}

/** JWT payload'ını çözer (imza doğrulaması sunucuda yapılır; burada yalnız görüntüleme). */
function decodeToken(token: string | null): AuthUser | null {
  if (!token) return null;
  try {
    const [, payloadB64] = token.split(".");
    if (!payloadB64) return null;
    const json = atob(payloadB64.replace(/-/g, "+").replace(/_/g, "/"));
    const claims = JSON.parse(json) as {
      sub?: string;
      role?: string;
      display_name?: string;
      exp?: number;
    };
    // Süresi dolmuş token'ı reddet.
    if (typeof claims.exp === "number" && claims.exp * 1000 <= Date.now()) {
      return null;
    }
    const username = claims.sub ?? "user";
    return {
      username,
      fullName: claims.display_name || username,
      role: normalizeRole(claims.role),
    };
  } catch {
    return null;
  }
}

const AuthCtx = createContext<AuthState | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<AuthUser | null>(() =>
    decodeToken(localStorage.getItem(TOKEN_KEY)),
  );
  const [ready, setReady] = useState(false);

  useEffect(() => {
    // Açılışta token'ı yeniden çöz (süre dolmuşsa temizle).
    const decoded = decodeToken(localStorage.getItem(TOKEN_KEY));
    if (!decoded && localStorage.getItem(TOKEN_KEY)) {
      localStorage.removeItem(TOKEN_KEY);
    }
    setUser(decoded);
    setReady(true);

    // 401 / oturum sonlanınca kullanıcıyı temizle → guard /login'e yönlendirir.
    const unauthorized = () => setUser(null);
    setLogoutCallback(unauthorized);
    window.addEventListener("edgegateway:unauthorized", unauthorized);
    return () => window.removeEventListener("edgegateway:unauthorized", unauthorized);
  }, []);

  const login = useCallback(async (username: string, password: string) => {
    await apiLogin({ username, password }); // token'ı localStorage'a yazar
    const decoded = decodeToken(localStorage.getItem(TOKEN_KEY));
    setUser(decoded);
  }, []);

  const logout = useCallback(() => {
    apiLogout(); // token'ı temizler + logoutCallback tetikler
    setUser(null);
  }, []);

  const hasRole = useCallback(
    (min: RbacRole) => !!user && ROLE_LEVEL[user.role] >= ROLE_LEVEL[min],
    [user],
  );

  const value = useMemo<AuthState>(
    () => ({ user, ready, login, logout, hasRole }),
    [user, ready, login, logout, hasRole],
  );

  return <AuthCtx.Provider value={value}>{children}</AuthCtx.Provider>;
}

export function useAuth(): AuthState {
  const ctx = useContext(AuthCtx);
  if (!ctx) throw new Error("useAuth must be used within <AuthProvider>");
  return ctx;
}

/** İnsan-okunur rol etiketi + rozet rengi. */
export function roleBadge(role: RbacRole): { label: string; className: string } {
  switch (role) {
    case "admin":
      return { label: "Admin", className: "bg-rose-500/15 text-rose-400 border-rose-500/30" };
    case "supervisor":
      return { label: "Supervisor", className: "bg-amber-500/15 text-amber-400 border-amber-500/30" };
    case "operator":
      return { label: "Operator", className: "bg-sky-500/15 text-sky-400 border-sky-500/30" };
    default:
      return { label: "Viewer", className: "bg-slate-500/15 text-slate-400 border-slate-500/30" };
  }
}
