// =====================================================
// EdgeGateway — Global light/dark theme control
//
// Koyu mod, `<html>` üzerindeki `dark` sınıfıyla yönetilir (Tailwind
// darkMode: "class"). Tercih localStorage'da saklanır ve oturumlar arası
// korunur. Varsayılan: dark (uygulama koyu-öncelikli tasarlanmıştır).
// İlk boyamada yanıp sönmeyi önlemek için sınıf index.html'deki satır-içi
// script tarafından React yüklenmeden ÖNCE uygulanır.
// =====================================================

export type Theme = "light" | "dark";

const STORAGE_KEY = "edgegateway_theme";

/** localStorage'daki tercihi okur; yoksa "dark". */
export function getStoredTheme(): Theme {
  try {
    const s = localStorage.getItem(STORAGE_KEY);
    if (s === "light" || s === "dark") return s;
  } catch {
    /* localStorage erişilemezse varsayılana düş */
  }
  return "dark";
}

/** `dark` sınıfını ve native color-scheme ipucunu köke uygular. */
export function applyTheme(theme: Theme): void {
  const root = document.documentElement;
  root.classList.toggle("dark", theme === "dark");
  // Native form denetimleri / kaydırma çubukları temayı benimsesin.
  root.style.colorScheme = theme;
}

/** Tercihi kaydeder ve hemen uygular. */
export function setTheme(theme: Theme): void {
  try {
    localStorage.setItem(STORAGE_KEY, theme);
  } catch {
    /* yoksay */
  }
  applyTheme(theme);
}
