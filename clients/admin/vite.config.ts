import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import path from "node:path";
import fs from "node:fs";

// Keep a local seed out of global define tables, logs and build outputs.
function localDemo(apiBase: string): import("vite").Plugin {
  let enabled = false;
  const local = new Set(["localhost", "127.0.0.1", "[::1]", "::1"]);
  const file = path.resolve(import.meta.dirname, "src/pages/login.demo-accounts.ts");
  return {
    name: "ghayl-admin-local-demo",
    apply: (_, environment) => environment.command === "serve" && !environment.isPreview,
    enforce: "post",
    configResolved(config) {
      const binding = config.server.host;
      const api = URL.canParse(apiBase) ? new URL(apiBase) : undefined;
      enabled = config.mode === "development" && !config.isProduction &&
        (!binding || (typeof binding === "string" && local.has(binding))) &&
        !!api && local.has(api.hostname) && ["http:", "https:"].includes(api.protocol) &&
        !api.username && !api.password;
    },
    transform(code, id, options) {
      if (!enabled || options?.ssr || path.resolve(id.split("?")[0]) !== file) return;
      const password = process.env.GHAYL_LOCAL_DEMO_PASSWORD;
      if (!password?.trim()) return;
      const payload = JSON.stringify(makeLocalSeed(password));
      return { code: "const __GHAYL_ADMIN_DEMO_JSON__ = " + JSON.stringify(payload) + ";\n" + code, map: null };
    },
  };
}

function makeLocalSeed(password: string) {
  return {
    email: "superadmin@root.com",
    password,
    tenant: "root",
    label: "SuperAdmin",
    initials: "SA",
    persona: "Platform administration · إدارة المنصة",
  };
}

export default defineConfig(({ command, mode, isPreview }) => {
  const env = loadEnv(mode, process.cwd(), "");
  const apiBase = env.VITE_API_BASE_URL ?? "http://localhost:5030";
  const https = process.env.GHAYL_WEB_HTTPS === "true"
    ? {
        pfx: fs.readFileSync(process.env.GHAYL_WEB_PFX_PATH ?? ""),
        passphrase: process.env.GHAYL_WEB_PFX_PASSWORD ?? "",
      }
    : undefined;

  return {
    plugins: [react(), tailwindcss(), localDemo(apiBase)],
    define: {
      __GHAYL_LOCAL_SIGNIN__: JSON.stringify(command === "serve" && mode === "development" &&
        !isPreview && !!process.env.GHAYL_LOCAL_DEMO_PASSWORD?.trim()),
    },
    resolve: {
      alias: {
        "@": path.resolve(import.meta.dirname, "./src"),
      },
    },
    build: {
      license: { fileName: "licenses/bundled-dependencies.txt" },
      // Left to its defaults, Rolldown splits the code the entry loads up front into ~45 tiny
      // chunks. Each compresses on its own, which costs ~15 KiB gzip on first load over a few
      // larger files. These groups put everything the entry statically imports (the `$initial`
      // tag) into one vendor chunk and one app chunk. Route pages stay lazy: they aren't
      // `$initial`, so automatic chunking still handles them. See #1462.
      rolldownOptions: {
        output: {
          codeSplitting: {
            groups: [
              { name: "vendor", test: /node_modules[\\/]/, tags: ["$initial"], priority: 2 },
              { name: "app", tags: ["$initial"], priority: 1 },
            ],
          },
        },
      },
      // The vendor chunk is ~560 KB minified (~175 KiB gzip) on purpose, see above.
      chunkSizeWarningLimit: 600,
    },
    server: {
      https,
      port: 5173,
      strictPort: true,
      proxy: {
        // ws: true forwards the WebSocket upgrade for SignalR's hub at /api/v1/realtime/hub
        // (config.json ships apiBase "", so the hub goes through this proxy). Without it the
        // negotiate succeeds over HTTP but the upgrade lands on Vite's own server and the
        // connection falls back to a slower transport.
        "/api": { target: apiBase, changeOrigin: true, secure: false, ws: true },
        // The admin's own Health page is also /health: a browser navigation (Accept: text/html,
        // e.g. a refresh or deep link) must get the SPA; only the page's API probes are proxied.
        "/health": {
          target: apiBase,
          changeOrigin: true,
          secure: false,
          bypass: (req) => (req.headers.accept?.includes("text/html") ? "/index.html" : undefined),
        },
        "/openapi": { target: apiBase, changeOrigin: true, secure: false },
        "/scalar": { target: apiBase, changeOrigin: true, secure: false },
      },
    },
  };
});
