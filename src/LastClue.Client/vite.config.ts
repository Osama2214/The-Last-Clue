import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The bundle is written into the web project's wwwroot, where ASP.NET serves it.
// Fixed file names let the Razor shell reference it with asp-append-version.
export default defineConfig(({ mode }) => ({
  plugins: [react()],
  build: {
    outDir: "../LastClue.Web/wwwroot/app",
    emptyOutDir: true,
    sourcemap: mode === "development",
    rollupOptions: {
      input: "src/main.tsx",
      output: {
        entryFileNames: "main.js",
        chunkFileNames: "main-[name].js",
        assetFileNames: "main[extname]",
      },
    },
  },
}));
