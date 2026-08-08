import { useCallback, useEffect, useRef, useState } from "react";
import { Bell, Check, CheckCheck, Loader2 } from "lucide-react";
import {
  getNotifications,
  getUnreadCount,
  acknowledgeNotification,
  acknowledgeAllNotifications,
  type AppNotification,
} from "@/api/notifications";

const TYPE_DOT: Record<string, string> = {
  approval: "bg-amber-400",
  assignment: "bg-sky-400",
  alarm: "bg-red-400",
  info: "bg-slate-400",
};

function timeAgo(iso: string): string {
  const d = new Date(iso).getTime();
  if (Number.isNaN(d)) return "";
  const s = Math.floor((Date.now() - d) / 1000);
  if (s < 60) return "just now";
  if (s < 3600) return `${Math.floor(s / 60)}m ago`;
  if (s < 86400) return `${Math.floor(s / 3600)}h ago`;
  return new Date(iso).toLocaleDateString();
}

export default function NotificationCenter() {
  const [open, setOpen] = useState(false);
  const [count, setCount] = useState(0);
  const [items, setItems] = useState<AppNotification[]>([]);
  const [loading, setLoading] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

  const refreshCount = useCallback(async () => {
    try {
      const { count } = await getUnreadCount();
      setCount(count);
    } catch {
      /* ignore transient errors */
    }
  }, []);

  // Poll the unread count.
  useEffect(() => {
    refreshCount();
    const iv = setInterval(refreshCount, 20_000);
    return () => clearInterval(iv);
  }, [refreshCount]);

  // Load the list when the dropdown opens.
  const loadList = useCallback(async () => {
    setLoading(true);
    try {
      setItems(await getNotifications());
    } catch {
      setItems([]);
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (open) loadList();
  }, [open, loadList]);

  // Close on outside click.
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener("mousedown", onDown);
    return () => document.removeEventListener("mousedown", onDown);
  }, [open]);

  const ackOne = async (id: string) => {
    try {
      await acknowledgeNotification(id);
      setItems((prev) =>
        prev.map((n) => (n.id === id ? { ...n, isAcknowledged: true } : n)),
      );
      refreshCount();
    } catch {
      /* ignore */
    }
  };

  const ackAll = async () => {
    try {
      await acknowledgeAllNotifications();
      setItems((prev) => prev.map((n) => ({ ...n, isAcknowledged: true })));
      setCount(0);
    } catch {
      /* ignore */
    }
  };

  return (
    <div ref={rootRef} className="relative">
      <button
        onClick={() => setOpen((o) => !o)}
        title="Notifications"
        aria-label="Notifications"
        className="relative p-2 rounded-md text-gray-400 hover:text-white hover:bg-gray-800 transition-colors"
      >
        <Bell size={18} />
        {count > 0 && (
          <span className="absolute -top-0.5 -right-0.5 min-w-[16px] h-4 px-1 rounded-full bg-red-500 text-white text-[10px] font-bold flex items-center justify-center">
            {count > 99 ? "99+" : count}
          </span>
        )}
      </button>

      {open && (
        <div className="absolute right-0 mt-2 w-80 max-h-[26rem] overflow-y-auto rounded-lg bg-gray-900 border border-gray-700 shadow-2xl z-50">
          <div className="flex items-center justify-between px-3 py-2 border-b border-gray-800 sticky top-0 bg-gray-900">
            <span className="text-xs font-semibold text-gray-200">
              Notifications
            </span>
            <button
              onClick={ackAll}
              disabled={count === 0}
              className="flex items-center gap-1 text-[11px] text-gray-400 hover:text-white disabled:opacity-40"
            >
              <CheckCheck size={13} /> Acknowledge all
            </button>
          </div>

          {loading ? (
            <div className="px-4 py-8 text-center text-gray-500 text-xs flex items-center justify-center gap-2">
              <Loader2 size={14} className="animate-spin" /> Loading…
            </div>
          ) : items.length === 0 ? (
            <div className="px-4 py-8 text-center text-gray-600 text-xs">
              No notifications.
            </div>
          ) : (
            <ul className="divide-y divide-gray-800">
              {items.map((n) => (
                <li
                  key={n.id}
                  className={`px-3 py-2.5 flex gap-2 ${
                    n.isAcknowledged ? "opacity-50" : ""
                  }`}
                >
                  <span
                    className={`mt-1.5 w-1.5 h-1.5 rounded-full shrink-0 ${
                      TYPE_DOT[n.type] ?? TYPE_DOT.info
                    }`}
                  />
                  <div className="min-w-0 flex-1">
                    <div className="text-xs font-medium text-gray-200">
                      {n.title}
                    </div>
                    <div className="text-[11px] text-gray-400 leading-snug">
                      {n.message}
                    </div>
                    <div className="text-[10px] text-gray-600 mt-0.5">
                      {timeAgo(n.createdAt)}
                    </div>
                  </div>
                  {!n.isAcknowledged && (
                    <button
                      onClick={() => ackOne(n.id)}
                      title="Mark as read"
                      className="shrink-0 self-start p-1 rounded text-gray-500 hover:text-emerald-400 hover:bg-gray-800"
                    >
                      <Check size={13} />
                    </button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </div>
  );
}
