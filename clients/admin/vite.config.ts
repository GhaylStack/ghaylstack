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
    name: 'ghayl-admin-local-demo',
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
      const payload = JSON.stringify({ password, ...operator })
      return {
        code: `const __GHAYL_ADMIN_DEMO_JSON__ = ${JSON.stringify(payload)};\n${code}`,
        map: null,
      }
    },
  }
}

export default defineConfig(({ command, mode, isPreview }) => {
  const { VITE_API_BASE_URL } = loadEnv(mode, process.cwd(), '')
  const target = VITE_API_BASE_URL ?? 'http://localhost:5030'
  const proxy = { target, changeOrigin: true, secure: false }
  const development = command === 'serve' && mode === 'development' && !isPreview
  const showSignIn = development && Boolean(process.env.GHAYL_LOCAL_DEMO_PASSWORD?.trim())

  return {
    plugins: [react(), tailwind(), demoReader(target, development)],
    define: { __GHAYL_LOCAL_SIGNIN__: JSON.stringify(showSignIn) },
    resolve: { alias: { '@': source } },
    server: {
      port: 5173,
      strictPort: true,
      https: process.env.GHAYL_WEB_HTTPS === 'true' ? {
        pfx: readFileSync(process.env.GHAYL_WEB_PFX_PATH ?? ''),
        passphrase: process.env.GHAYL_WEB_PFX_PASSWORD ?? '',
      } : undefined,
      proxy: {
        '/api': { ...proxy, ws: true },
        '/openapi': { ...proxy },
        '/scalar': { ...proxy },
        '/health': {
          ...proxy,
          bypass(request) {
            return request.headers.accept?.includes('text/html') ? '/index.html' : undefined
          },
        },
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
const operator = {
  email: "superadmin@root.com",
  tenant: "root",
  label: "SuperAdmin",
  initials: "SA",
  persona: "Platform administration · إدارة المنصة"
}
