// =====================================================
// EdgeGateway — Toast Notification System
// Provides SBO write confirmations, error toasts, and
// transient status messages across the SCADA UI.
// =====================================================

import {
  createContext,
  useCallback,
  useContext,
  useState,
  type ReactNode,
} from "react";
import { AlertTriangle, CheckCircle, Info, X, XCircle } from "lucide-react";

// ──────────────────────────────────────────── Types
export type ToastVariant = "success" | "error" | "warning" | "info";

export interface Toast {
  id: string;
  variant: ToastVariant;
  title: string;
  message?: string;
  /** Auto-dismiss duration in ms. 0 = manual dismiss only */
  duration: number;
}

interface ToastContextValue {
  toasts: Toast[];
  addToast: (
    variant: ToastVariant,
    title: string,
    message?: string,
    duration?: number,
  ) => void;
  removeToast: (id: string) => void;
}

// ──────────────────────────────────────────── Context
const ToastContext = createContext<ToastContextValue | null>(null);

let toastId = 0;
function nextId(): string {
  return `toast-${++toastId}-${Date.now()}`;
}

// ──────────────────────────────────────────── Provider
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);

  const addToast = useCallback(
    (
      variant: ToastVariant,
      title: string,
      message?: string,
      duration: number = 4000,
    ) => {
      const id = nextId();
      const toast: Toast = { id, variant, title, message, duration };
      setToasts((prev) => [...prev.slice(-7), toast]); // cap at 8

      if (duration > 0) {
        setTimeout(() => {
          setToasts((prev) => prev.filter((t) => t.id !== id));
        }, duration);
      }
    },
    [],
  );

  const removeToast = useCallback((id: string) => {
    setToasts((prev) => prev.filter((t) => t.id !== id));
  }, []);

  return (
    <ToastContext.Provider value={{ toasts, addToast, removeToast }}>
      {children}
      <ToastContainer />
    </ToastContext.Provider>
  );
}

// ──────────────────────────────────────────── Hook
export function useToast(): ToastContextValue {
  const ctx = useContext(ToastContext);
  if (!ctx) throw new Error("useToast must be used within ToastProvider");
  return ctx;
}

// ──────────────────────────────────────────── Container
function ToastContainer() {
  const { toasts, removeToast } = useToast();

  if (toasts.length === 0) return null;

  return (
    <div
      className="fixed top-4 right-4 z-[9999] flex flex-col gap-2 max-w-sm w-full pointer-events-none"
      aria-live="polite"
    >
      {toasts.map((t) => (
        <ToastItem key={t.id} toast={t} onDismiss={() => removeToast(t.id)} />
      ))}
    </div>
  );
}

// ──────────────────────────────────────────── Item
const ICON_CLASS: Record<ToastVariant, string> = {
  success: "text-emerald-400",
  error: "text-red-400",
  warning: "text-amber-400",
  info: "text-cyan-400",
};

const BORDER_CLASS: Record<ToastVariant, string> = {
  success: "border-emerald-800/60",
  error: "border-red-800/60",
  warning: "border-amber-800/60",
  info: "border-slate-700/60",
};

const ToastIcon = {
  success: CheckCircle,
  error: XCircle,
  warning: AlertTriangle,
  info: Info,
};

function ToastItem({
  toast,
  onDismiss,
}: {
  toast: Toast;
  onDismiss: () => void;
}) {
  const Icon = ToastIcon[toast.variant];

  return (
    <div
      role="alert"
      className={`pointer-events-auto flex items-start gap-2.5 px-3 py-2.5 bg-slate-900 border ${BORDER_CLASS[toast.variant]} rounded-lg shadow-xl animate-slide-in`}
      style={{
        animation: "slideInRight 0.25s ease-out",
      }}
    >
      <Icon
        size={16}
        className={`shrink-0 mt-0.5 ${ICON_CLASS[toast.variant]}`}
      />
      <div className="flex-1 min-w-0">
        <div className="text-xs font-semibold text-slate-200 truncate">
          {toast.title}
        </div>
        {toast.message && (
          <div className="text-[11px] text-slate-400 leading-snug mt-0.5 line-clamp-2">
            {toast.message}
          </div>
        )}
      </div>
      <button
        onClick={onDismiss}
        className="shrink-0 text-slate-500 hover:text-slate-300 p-0.5 -mr-1 -mt-0.5 focus:outline-none"
        aria-label="Kapat"
      >
        <X size={13} />
      </button>
    </div>
  );
}
