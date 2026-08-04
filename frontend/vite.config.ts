import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import path from "path";

// https://vite.dev/config/
export default defineConfig({
  base: "/",
  plugins: [react()],
  resolve: {
    alias: {
      "@": path.resolve(__dirname, "./src"),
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
    outDir: "../src/EdgeGateway.Host/wwwroot",
    emptyOutDir: true,
    // Kaynak haritaları üretim imajına dahil edilmez: ~3.2 MB'lık .map dosyası
    // kenar cihazlarda (Raspberry Pi vb.) gereksiz yer kaplar ve kaynak kodu ifşa eder.
    // Hata ayıklama için: npm run build -- --sourcemap
    sourcemap: false,
  },
});
