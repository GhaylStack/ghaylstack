import { readFileSync } from 'node:fs'
import { isAbsolute, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import tailwind from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig, loadEnv, type Plugin } from 'vite'

const source = fileURLToPath(new URL('./src', import.meta.url))
const reader = resolve(source, 'pages/login.demo-accounts.ts')
const localNames = new Set(['127.0.0.1', 'localhost', '::1', '[::1]'])

function localApi(target: string): boolean {
  try {
    const url = new URL(target)
    return (url.protocol === 'http:' || url.protocol === 'https:')
      && localNames.has(url.hostname)
      && !url.username && !url.password
  } catch {
    return false
  }
}

function demoReader(target: string, development: boolean): Plugin {
  let allowed = false
  return {
    name: 'ghayl-dashboard-local-demo',
    enforce: 'post',
    apply: (_, env) => env.command === 'serve' && !env.isPreview,
    configResolved({ command, mode, isProduction, server }) {
      const binding = server.host
      allowed = development && command === 'serve' && mode === 'development'
        && isProduction === false
        && (!binding || (typeof binding === 'string' && localNames.has(binding)))
        && localApi(target)
    },
    transform(code, id, options) {
      if (!allowed || options?.ssr || this?.environment?.config?.consumer === 'server') return
      const [file] = id.split('?', 1)
      if (!file || !isAbsolute(file) || resolve(file) !== reader) return

      // Resolve the input only for this browser module. Never put it in Vite's define table.
      const password = process.env.GHAYL_LOCAL_DEMO_PASSWORD
      if (!password?.trim()) return
      const payload = JSON.stringify({ password, groups })
      return {
        code: `const __GHAYL_DASHBOARD_DEMO_JSON__ = ${JSON.stringify(payload)};\n${code}`,
        map: null,
      }
    },
  }
}

function directApi(apiBase: string): Plugin {
  const file = new URL('./public/config.json', import.meta.url)
  return {
    name: 'ghayl-dev-direct-api-config',
    apply: 'serve',
    configureServer({ middlewares }) {
      middlewares.use((request, response, next) => {
        const path = request.url?.split('?', 1)[0]
        if (path !== '/config.json') return next()

        let settings: object = {}
        try {
          const data: unknown = JSON.parse(readFileSync(file, 'utf8'))
          if (data && typeof data === 'object' && !Array.isArray(data)) settings = data
        } catch {
          // A missing or incomplete local file still permits the development API override.
        }

        response.setHeader('Cache-Control', 'no-store')
        response.setHeader('Content-Type', 'application/json')
        response.end(JSON.stringify({ ...settings, apiBase }))
      })
    },
  }
}

export default defineConfig(({ command, mode, isPreview }) => {
  const { VITE_API_BASE_URL } = loadEnv(mode, process.cwd(), '')
  const target = VITE_API_BASE_URL ?? 'https://localhost:7030'
  const proxy = { target, changeOrigin: true, secure: false }
  const development = command === 'serve' && mode === 'development' && !isPreview
  const showSignIn = development && Boolean(process.env.GHAYL_LOCAL_DEMO_PASSWORD?.trim())

  return {
    plugins: [directApi(target), react(), tailwind(), demoReader(target, development)],
    define: { __GHAYL_LOCAL_SIGNIN__: JSON.stringify(showSignIn) },
    resolve: { alias: { '@': source } },
    server: {
      port: 5174,
      strictPort: true,
      https: process.env.GHAYL_WEB_HTTPS === 'true' ? {
        pfx: readFileSync(process.env.GHAYL_WEB_PFX_PATH ?? ''),
        passphrase: process.env.GHAYL_WEB_PFX_PASSWORD ?? '',
      } : undefined,
      proxy: {
        '/api': { ...proxy, ws: true },
        '/openapi': { ...proxy },
        '/scalar': { ...proxy },
        '/health': { ...proxy },
      },
    },
    build: {
      chunkSizeWarningLimit: 600,
      license: { fileName: 'licenses/bundled-dependencies.txt' },
      rolldownOptions: {
        output: {
          codeSplitting: {
            groups: [
              { name: 'vendor', priority: 2, tags: ['$initial'], test: /node_modules[\\/]/ },
              { name: 'app', priority: 1, tags: ['$initial'] },
            ],
          },
        },
      },
    },
  }
})

// Public synthetic display data for the development reader.
const groups = [
  {
    tenant: "root",
    tenantLabel: "Root",
    blurb: "Admin console only · لوحة الإدارة فقط",
    accounts: [
      {
        email: "admin@root.com",
        firstName: "Root",
        lastName: "Admin",
        tier: "tenant-admin",
        persona: "Tenant administrator · مدير المؤسسة"
      }
    ]
  },
  {
    tenant: "acme",
    tenantLabel: "Acme Corp",
    blurb: "Service and catalog teams · فرق الخدمة والمنتجات",
    accounts: [
      {
        email: "admin@acme.com",
        firstName: "Acme",
        lastName: "Admin",
        tier: "tenant-admin",
        persona: "Tenant administrator · مدير المؤسسة"
      },
      {
        email: "manager@acme.com",
        firstName: "Maya",
        lastName: "Lin",
        tier: "manager",
        persona: "Product coordination · تنسيق المنتجات"
      },
      {
        email: "support@acme.com",
        firstName: "Sam",
        lastName: "Rivera",
        tier: "support",
        persona: "Service desk · مكتب الدعم"
      },
      {
        email: "alice@acme.com",
        firstName: "Alice",
        lastName: "Nguyen",
        tier: "basic",
        persona: "Team member · عضو الفريق"
      },
      {
        email: "bob@acme.com",
        firstName: "Bob",
        lastName: "Patel",
        tier: "basic",
        persona: "Team member · عضو الفريق"
      }
    ]
  },
  {
    tenant: "globex",
    tenantLabel: "Globex",
    blurb: "New organization · مؤسسة جديدة",
    accounts: [
      {
        email: "admin@globex.com",
        firstName: "Globex",
        lastName: "Admin",
        tier: "tenant-admin",
        persona: "Tenant administrator · مدير المؤسسة"
      },
      {
        email: "dave@globex.com",
        firstName: "Dave",
        lastName: "Hartwell",
        tier: "basic",
        persona: "Team member · عضو الفريق"
      }
    ]
  }
]
