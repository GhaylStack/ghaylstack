// Run against the real Vite configuration. No listener or external service is needed.
// From either web client, run node ../../tools/independence/demo-boundaries.mjs.
import assert from "node:assert/strict"
import { randomUUID } from "node:crypto"
import { createRequire } from "node:module"
import { pathToFileURL } from "node:url"
import path from "node:path"

const name = path.basename(process.cwd())
assert.ok(name === "admin" || name === "dashboard")
const localRequire = createRequire(path.resolve("package.json"))
const {createServer, build} = await import(pathToFileURL(localRequire.resolve("vite")))
const secret = randomUUID() + ".test"
const fixture = "/src/pages/login.demo-accounts.ts"
const identifier = "__GHAYL_" + name.toUpperCase() + "_DEMO_JSON__"
const other = name === "admin" ? "DASHBOARD" : "ADMIN"
let checks = 0
async function inspect({host, backend, configured, mode = "development", allowed}) {
  process.env.VITE_API_BASE_URL = backend
  if (configured) process.env.GHAYL_LOCAL_DEMO_PASSWORD = secret
  else delete process.env.GHAYL_LOCAL_DEMO_PASSWORD
  const server = await createServer({
    mode, logLevel: "error", envFile: false,
    optimizeDeps: {noDiscovery: true,include: []},
    server: {middlewareMode: true,host,hmr: false,watch: null},
  })
  try {
    const view = await server.transformRequest(fixture)
    assert.ok(view)
    assert.equal(view.code.includes(secret), allowed, "seed visibility")
    assert.equal(view.code.includes("const " + identifier + " = "), allowed)
    assert.ok(!view.code.includes("__GHAYL_" + other + "_DEMO_JSON__"))
    assert.ok(!JSON.stringify(view.map).includes(secret))
    const unrelated = await server.transformRequest("/src/pages/login.tsx")
    assert.ok(unrelated && !unrelated.code.includes(secret))
    assert.ok(!JSON.stringify(server.config.define ?? {}).includes(secret))
    checks++
  } finally { await server.close() }
}
delete process.env.GHAYL_WEB_HTTPS
const defaults = {host:"localhost",backend:"http://localhost:5030",configured:true,allowed:false}
await inspect({...defaults,allowed:true})
await inspect({...defaults,host:"127.0.0.1",backend:"https://127.0.0.1:7030",allowed:true})
await inspect({...defaults,configured:false})
await inspect({...defaults,mode:"staging"})
await inspect({...defaults,host:"0.0.0.0"})
await inspect({...defaults,host:true})
await inspect({...defaults,backend:"https://example.invalid"})
await inspect({...defaults,backend:"https://localhost.example.invalid"})
await inspect({...defaults,backend:"file:///tmp/local"})
process.env.VITE_API_BASE_URL = defaults.backend
process.env.GHAYL_LOCAL_DEMO_PASSWORD = secret
for(const [nodeEnv, minify] of [["development",false],["production",false],["production",true]]) {
  process.env.NODE_ENV = nodeEnv
  const result = await build({
    mode:"production",logLevel:"error",envFile:false,
    build:{minify,write:false,copyPublicDir:false,sourcemap:true}
  })
  const chunks = [].concat(result).flatMap(x=>x.output)
  assert.ok(chunks.length > 3)
  for (const file of chunks) {
    const body = file.code ?? (typeof file.source === "string" ? file.source : Buffer.from(file.source ?? []).toString())
    assert.ok(!body.includes(secret), "seed present in build")
    assert.ok(!body.includes(identifier), "injected identifier present in build")
    assert.ok(!/login[.]demo-accounts|demo-accounts-dialog/.test(file.fileName))
  }
  checks++
}
console.log(JSON.stringify({client:name, checks, devContexts:9, productionBuilds:3, localOnly:true}))
