import { defineConfig, loadEnv, type Plugin } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import fs from "node:fs";
import path from "node:path";

// Keep a local seed out of global define tables, logs and build outputs.
function localDemo(apiBase: string): import("vite").Plugin {
  let enabled = false;
  const local = new Set(["localhost", "127.0.0.1", "[::1]", "::1"]);
  const file = path.resolve(import.meta.dirname, "src/pages/login.demo-accounts.ts");
  return {
    name: "ghayl-dashboard-local-demo",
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
      return { code: "const __GHAYL_DASHBOARD_DEMO_JSON__ = " + JSON.stringify(payload) + ";\n" + code, map: null };
    },
  };
}

function makeLocalSeed(password: string) {
  function account(tenant: string, alias: string, firstName: string, lastName: string, tier: string, persona: string) {
    return { email: [alias, tenant + ".com"].join("@"), firstName, lastName, tier, persona };
  }

  function administrator(tenant: string, first: string) {
    return account(tenant, "admin", first, "Admin", "tenant-admin", "Tenant administrator · مدير المؤسسة");
  }

  return {
    password,
    groups: [
      { tenant: "root", tenantLabel: "Root", blurb: "Admin console only · لوحة الإدارة فقط",
        accounts: [administrator("root", "Root")] },
      { tenant: "acme", tenantLabel: "Acme Corp", blurb: "Service and catalog teams · فرق الخدمة والمنتجات",
        accounts: [
          administrator("acme", "Acme"),
          account("acme", "manager", "Maya", "Lin", "manager", "Product coordination · تنسيق المنتجات"),
          account("acme", "support", "Sam", "Rivera", "support", "Service desk · مكتب الدعم"),
          account("acme", "alice", "Alice", "Nguyen", "basic", "Team member · عضو الفريق"),
          account("acme", "bob", "Bob", "Patel", "basic", "Team member · عضو الفريق"),
        ] },
      { tenant: "globex", tenantLabel: "Globex", blurb: "New organization · مؤسسة جديدة",
        accounts: [
          administrator("globex", "Globex"),
          account("globex", "dave", "Dave", "Hartwell", "basic", "Team member · عضو الفريق"),
        ] },
    ],
  };
}

export default defineConfig(({ command, mode, isPreview }) => {
  const env = loadEnv(mode, process.cwd(), "");
  const apiBase = env.VITE_API_BASE_URL ?? "https://localhost:7030";
  const https = process.env.GHAYL_WEB_HTTPS === "true"
    ? {
        pfx: fs.readFileSync(process.env.GHAYL_WEB_PFX_PATH ?? ""),
        passphrase: process.env.GHAYL_WEB_PFX_PASSWORD ?? "",
      }
    : undefined;

  // Dev only: serve the runtime config with apiBase pointed straight at the API. This makes
  // REST + the long-lived SSE / SignalR streams hit localhost:7030 directly instead of being
  // proxied through Vite. Otherwise those streams hold connections on localhost:5174 and, under
  // HTTP/1.1's ~6-per-host cap, intermittently starve lazy route-chunk loads ("page won't load").
  // The committed public/config.json keeps apiBase="" as the same-origin production default.
  const devDirectApiConfig: Plugin = {
    name: "ghayl-dev-direct-api-config",
    apply: "serve",
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        const url = req.url ?? "";
        if (url !== "/config.json" && !url.startsWith("/config.json?")) {
          next();
          return;
        }
        let base: Record<string, unknown> = {};
        try {
          base = JSON.parse(
            fs.readFileSync(path.resolve(import.meta.dirname, "public/config.json"), "utf8"),
          ) as Record<string, unknown>;
        } catch {
          // Fall back to defaults if the file is missing/unreadable.
        }
        res.setHeader("Content-Type", "application/json");
        res.setHeader("Cache-Control", "no-store");
        res.end(JSON.stringify({ ...base, apiBase }));
      });
    },
  };

  return {
    plugins: [devDirectApiConfig, react(), tailwindcss(), localDemo(apiBase)],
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
      // Left to its defaults, Rolldown splits the code the entry loads up front into ~70 tiny
      // chunks. Each compresses on its own, which costs ~20 KiB gzip on first load over a few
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
      port: 5174,
      strictPort: true,
      proxy: {
        // ws: true forwards the WebSocket upgrade used by SignalR's hub
        // transport at /api/v1/realtime/hub. Without it the negotiate
        // succeeds over HTTP but the WS upgrade falls into Vite's own
        // dev server, so the chat status stalls on "CONNECTING" while
        // SignalR retries forever.
        "/api": { target: apiBase, changeOrigin: true, secure: false, ws: true },
        "/openapi": { target: apiBase, changeOrigin: true, secure: false },
        "/scalar": { target: apiBase, changeOrigin: true, secure: false },
        // Health probes live at the root (not under /api). Without this the
        // dashboard's /system/health page 404s in dev because Vite serves
        // the request itself instead of proxying to the API.
        "/health": { target: apiBase, changeOrigin: true, secure: false },
      },
    },
  };
});
