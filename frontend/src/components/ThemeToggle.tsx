import { useEffect, useState } from "react";
import { Sun, Moon } from "lucide-react";
import { getStoredTheme, setTheme, type Theme } from "@/theme";

/**
 * Işık/karanlık tema anahtarı. Sidebar ayak kısmında (AppLayout) ve yönetici
 * üst çubuğunda (ExecutiveLayout) kullanılır. Tercih localStorage'a yazılır.
 */
export default function ThemeToggle({
  collapsed = false,
  compact = false,
}: {
  /** Sidebar daraltıldığında yalnızca ikon gösterilir. */
  collapsed?: boolean;
  /** Üst çubuk için ikon-yalnız kompakt biçim. */
  compact?: boolean;
}) {
  const [theme, setThemeState] = useState<Theme>(getStoredTheme);

  useEffect(() => {
    setTheme(theme);
  }, [theme]);

  const isDark = theme === "dark";
  const toggle = () => setThemeState(isDark ? "light" : "dark");
  const label = isDark ? "Light Mode" : "Dark Mode";

  if (compact) {
    return (
      <button
        onClick={toggle}
        title={label}
        aria-label={label}
        className="p-2 rounded-md text-gray-400 hover:text-white hover:bg-gray-800 transition-colors"
      >
        {isDark ? <Sun size={16} /> : <Moon size={16} />}
      </button>
    );
  }

  return (
    <button
      onClick={toggle}
      title={label}
      aria-label={label}
      className={`flex items-center gap-3 w-full rounded-md text-sm text-gray-400 hover:bg-gray-800/60 hover:text-gray-200 transition-colors ${
        collapsed ? "justify-center px-2 py-2" : "px-3 py-2"
      }`}
    >
      {isDark ? <Sun size={18} /> : <Moon size={18} />}
      {!collapsed && <span>{label}</span>}
    </button>
  );
}
