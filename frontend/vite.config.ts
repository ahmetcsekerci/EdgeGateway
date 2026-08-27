import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import path from "path";

// https://vite.dev/config/
export default defineConfig({
  base: "/",
  plugins: [react()],
  resolve: {
    alias: {
      "@": path.resolve(import.meta.dirname, "./src"),
    },
  },
  server: {
    port: 5173,
    proxy: {
      "/api": {
        target: "http://localhost:5000",
        changeOrigin: true,
      },
      "/hubs": {
        target: "http://localhost:5000",
        changeOrigin: true,
        ws: true,
      },
    },
  },
  build: {
    // STAB-4 consumes the production dependency graph as a CI artifact. Keeping
    // Vite's hashed output names preserves normal immutable-cache semantics.
    manifest: true,
    outDir: "../src/EdgeGateway.Host/wwwroot",
    emptyOutDir: true,
    // Kaynak haritaları üretim imajına dahil edilmez: ~3.2 MB'lık .map dosyası
    // kenar cihazlarda (Raspberry Pi vb.) gereksiz yer kaplar ve kaynak kodu ifşa eder.
    // Hata ayıklama için: npm run build -- --sourcemap
    sourcemap: false,
    // CSS küçültme kapalı: Vite 8 (rolldown) küçültme için lightningcss kullanır;
    // lightningcss'in platforma özgü native ikilisi (musl-arm64) çapraz-platform
    // Docker derlemesinde npm tarafından güvenilmez atlanıyor (npm/cli#4828).
    // Küçültmeyi kapatmak native ikili gereksinimini kaldırır; CSS gzip ile zaten
    // küçüktür ve JS küçültme (oxc) etkilenmez.
    cssMinify: false,
  },
});
