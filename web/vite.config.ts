import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  build: {
    rollupOptions: {
      output: {
        manualChunks(id) {
          if (/node_modules\/(?:react|react-dom|scheduler)\//.test(id)) {
            return "react";
          }
        },
      },
      onwarn(warning, warn) {
        // SignalR marks two function declarations as pure. Rollup already strips these no-op annotations.
        if (
          warning.code === "INVALID_ANNOTATION" &&
          warning.id?.endsWith("/@microsoft/signalr/dist/esm/Utils.js")
        ) {
          return;
        }
        warn(warning);
      },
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
});
