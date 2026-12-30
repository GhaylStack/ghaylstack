// Run with node --test checks/contracts.test.mjs (Node 22.15+).
// Requests are intercepted in-process. No listener or deployment is required.
import test from "node:test"
import assert from "node:assert/strict"
import { registerHooks } from "node:module"
import { existsSync, readFileSync } from "node:fs"
import ts from "typescript"

const root = new URL("../src/", import.meta.url)
registerHooks({
  resolve(name, context, next) {
    const aliased = name.startsWith("@/")
    if (!aliased && !(name.startsWith(".") && context.parentURL?.startsWith(root.href))) return next(name, context)
    const url = new URL(aliased ? name.slice(2) : name, aliased ? root : context.parentURL)
    if (!url.href.startsWith(root.href)) throw new Error("Import outside client")
    for (const extension of [".ts", ".tsx"]) {
      if (existsSync(new URL(url.href + extension))) return { url: url.href + extension, shortCircuit: true }
    }
    return next(name, context)
  },
  load(url, context, next) {
    if (!url.startsWith(root.href) || !/\.tsx?$/.test(url)) return next(url, context)
    const source = readFileSync(new URL(url), "utf8").replaceAll("import.meta.env.DEV", "false")
    const transpiled = ts.transpileModule(source, {
      compilerOptions: { target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext, jsx: ts.JsxEmit.ReactJSX },
      fileName: url,
    })
    return { format: "module", source: transpiled.outputText, shortCircuit: true }
  },
})

function storage() {
  const data = new Map()
  return {
    getItem: key => data.get(key) ?? null,
    setItem: (key, value) => data.set(key, String(value)),
    removeItem: key => data.delete(key),
    clear: () => data.clear(),
  }
}
globalThis.window = new EventTarget()
globalThis.location = new URL("https://console.example.test")
globalThis.localStorage = storage()
globalThis.sessionStorage = storage()
globalThis.fetch = async () => { throw new Error("Unexpected request") }
const { loadRuntimeConfig, env } = await import("@/env")
const { apiFetch, ApiRequestError, describeError } = await import("@/lib/api-client")
const { tokenStore, beginSession, currentSession } = await import("@/auth/token-store")
const { decodeJwt, isTokenExpired } = await import("@/auth/jwt")
const { evaluateInactivity, markSignedOut, consumeSignedOutReason } = await import("@/auth/inactivity")
const { safeBrandAsset, isPaletteColor } = await import("@/lib/branding-assets")
const { updateMyProfile, searchUsers } = await import("@/api/users")
const { getAuditSummary } = await import("@/api/audits")
const { getReadiness } = await import("@/api/health")
const { planTermPrice } = await import("@/api/billing")
const regional = await import("@/lib/regional")
const { statusKey, INVOICE_STATUS_KEYS } = await import("@/lib/status-keys")
const token = (sub, nonce = 0) => ["test", Buffer.from(JSON.stringify({ sub, nonce, name: "سالم É." })).toString("base64url"), "local"].join(".")
const ok = data => Response.json(data)
const empty = () => new Response(null, { status: 204 })

test("configuration is guarded, fetched once, and validated per field", async () => {
  assert.throws(() => env.apiBase)
  let requests = 0
  globalThis.fetch = async (url, init) => {
    requests++
    assert.equal(url, "/config.json")
    assert.equal(init.cache, "no-store")
    return ok({ apiBase: "https://api.example.test/", inactivityIdleMs: -10, inactivityWarningMs: 0,
      brandingAssetOrigins: ["https://assets.example.test"] })
  }
  await Promise.all([loadRuntimeConfig(), loadRuntimeConfig()])
  assert.equal(requests, 1)
  assert.equal(env.apiBase, "https://api.example.test")
  assert.equal(env.inactivityIdleMs, 600000)
  assert.equal(env.inactivityWarningMs, 60000)
})

test("regional precision, deployment dates, phone normalization and mixed currencies", () => {
  const { normalizePhone, validPhone, regionalDayKey, regionalHour, currencyStep, commonCurrency, canRequestTopup } = regional
  assert.equal(normalizePhone("٩١٢٣-۴۵۶۷"), "+96891234567")
  assert.equal(normalizePhone("00 44 (20) 7123.4567"), "+442071234567")
  assert.equal(normalizePhone("+968"), undefined)
  assert.equal(validPhone("+9681234567"), false)
  assert.equal(validPhone("+012345678"), false)
  assert.equal(regional.regionalMoney(17, "OMR", "ar-OM"), "OMR 17.000")
  assert.equal(currencyStep("OMR"), "0.001")
  assert.equal(currencyStep("JPY"), "1")
  assert.equal(commonCurrency([]), "OMR")
  assert.equal(commonCurrency(["USD", "OMR"]), null)
  assert.equal(canRequestTopup("OMR"), false)
  assert.equal(canRequestTopup("OMR", true), true)
  const date = new Date("2026-01-01T20:00:00Z")
  assert.equal(regionalDayKey(date), "2026-01-02")
  assert.equal(regionalHour(date), 0)
  assert.equal(regional.regionalDate(date, "ar-OM"), "02/01/2026")
  regional.configureRegional({ walletCurrencyAware: false })
  assert.equal(canRequestTopup("OMR", true), false)
  assert.equal(canRequestTopup("USD", false), true)
  regional.configureRegional()
})

test("session subject, UTF-8 claims and permission isolation", () => {
  assert.equal(decodeJwt("bad"), null)
  assert.equal(decodeJwt(token("one")).name, "سالم É.")
  assert.equal(isTokenExpired({}), false)
  assert.equal(isTokenExpired({ exp: Date.now() / 1000 + 7 }), true)
  beginSession("alpha", token("one"), "local")
  tokenStore.setPermissions(["a"])
  const original = currentSession()
  tokenStore.setTokens(token("one", 1), "rotated")
  assert.equal(original.aborted, false)
  assert.deepEqual(tokenStore.getPermissions(), ["a"])
  tokenStore.setTokens(token("two"), "local")
  assert.equal(original.aborted, true)
  assert.deepEqual(tokenStore.getPermissions(), [])
  tokenStore.setPermissions(["b"])
  tokenStore.setTenant("beta")
  assert.deepEqual(tokenStore.getPermissions(), [])
  localStorage.setItem("GhaylStack.admin.permissions", '["grant",false]')
  assert.deepEqual(tokenStore.getPermissions(), [])
  tokenStore.clear()
  assert.equal(tokenStore.getTenant(), "beta")
})

test("protected requests fail locally, anonymous requests omit Authorization", async () => {
  tokenStore.clear()
  let requests = 0
  globalThis.fetch = async (_url, init) => {
    requests++
    assert.equal(init.headers.get("Authorization"), null)
    assert.equal(init.headers.get("tenant"), "alpha")
    assert.equal(init.headers.get("Accept-Language"), "en-US")
    return empty()
  }
  await assert.rejects(apiFetch("/protected"), { status: 401 })
  await apiFetch("/anonymous", { skipAuth: true, headers: { tenant: "alpha" } })
  assert.equal(requests, 1)
})

test("an operator challenge sends one application header and never replays another tenant's session", async () => {
  const { issueToken, isTwoFactorRequiredError } = await import("@/auth/api")
  const previous = token("one")
  beginSession("original", previous, "local")
  let requests = 0
  globalThis.fetch = async (url, { method, headers, body }) => {
    requests++
    assert.equal(url, "https://api.example.test/api/v1/identity/token/issue")
    assert.equal(method, "POST")
    assert.equal(headers.get("tenant"), "chosen")
    assert.equal(headers.get("x-ghayl-app"), "admin")
    assert.equal(headers.has("authorization"), false)
    assert.deepEqual([...headers.keys()].filter(key => key.startsWith("x-")), ["x-ghayl-app"])
    assert.deepEqual(Object.keys(JSON.parse(body)).sort(), ["email", "password"])
    return Response.json({ code: "Identity.TwoFactorRequired" }, { status: 401 })
  }
  await assert.rejects(issueToken({ email: "test@example.invalid", password: "", tenant: "chosen" }), isTwoFactorRequiredError)
  assert.equal(requests, 1)
  assert.equal(tokenStore.getTenant(), "original")
  assert.equal(tokenStore.getAccessToken(), previous)
  tokenStore.clear()
})

test("concurrent 401 responses share one rotation, and replay once", async () => {
  beginSession("alpha", token("one"), "test")
  const next = token("one", 1)
  let retries = 0, rotations = 0
  globalThis.fetch = async (url, init) => {
    assert.equal(init.headers.has("x-ghayl-app"), false)
    if (url.endsWith("/refresh")) {
      rotations++
      assert.deepEqual(JSON.parse(init.body), { token: token("one"), refreshToken: "test" })
      assert.equal(init.headers.has("Authorization"), false)
      return ok({ token: next, refreshToken: "next" })
    }
    if (init.headers.get("Authorization") !== "Bearer " + next) return new Response(null, { status: 401 })
    retries++
    return ok(true)
  }
  assert.deepEqual(await Promise.all([apiFetch("/a"), apiFetch("/b")]), [true, true])
  assert.equal(rotations, 1)
  assert.equal(retries, 2)
})

test("a late response to the previous tenant cannot enter the active session", async () => {
  let finish
  globalThis.fetch = () => new Promise(resolve => { finish = resolve })
  const pending = apiFetch("/private")
  tokenStore.setTenant("other")
  finish(ok("unavailable"))
  await assert.rejects(pending, { name: "AbortError" })
})

test("profile writes preserve omitted fields and retry a version conflict once", async () => {
  let writes = 0, reads = 0
  globalThis.fetch = async (_url, init) => {
    if (init.method !== "PUT") {
      reads++
      return Response.json({ id: "u", firstName: "initial", lastName: null, phoneNumber: " 22 " },
        { headers: { ETag: 'W/"' + reads + '"' } })
    }
    writes++
    assert.equal(init.headers.get("If-Match"), '"' + reads + '"')
    assert.deepEqual(JSON.parse(init.body), { id: "u", firstName: "initial", lastName: null, phoneNumber: " 22 ",
      locale: "ar-OM", deleteCurrentImage: false })
    return writes === 1 ? new Response(null, { status: 412 }) : empty()
  }
  await updateMyProfile({ locale: "ar-OM" })
  assert.equal(writes, 2)
  assert.equal(reads, 2)
})

test("tenant selection stays in the header and filters retain false", async () => {
  globalThis.fetch = async (url, init) => {
    const parsed = new URL(url)
    assert.equal(parsed.searchParams.get("IsActive"), "false")
    assert.equal(parsed.searchParams.get("Search"), "a & b")
    assert.equal(parsed.searchParams.has("tenantId"), false)
    assert.equal(init.headers.get("tenant"), "target")
    return ok({ items: [] })
  }
  await searchUsers({ tenantId: "target", search: " a & b  ", isActive: false })
})

test("inactivity boundaries, one-shot notice, validation errors, own-key statuses", () => {
  assert.equal(evaluateInactivity(99, 0, 100, 3000).phase, "active")
  assert.deepEqual(evaluateInactivity(101, 0, 100, 3000), { phase: "warning", secondsLeft: 3 })
  assert.equal(evaluateInactivity(3100, 0, 100, 3000).phase, "expired")
  markSignedOut("inactivity")
  assert.equal(consumeSignedOutReason(), "inactivity")
  assert.equal(consumeSignedOutReason(), null)
  const error = new ApiRequestError(400, "fallback", { status: 400, detail: "bad", errors: { form: ["a", "", "b"] } })
  assert.match(describeError(error), /a.*b/)
  assert.equal(statusKey(INVOICE_STATUS_KEYS, "constructor"), undefined)
  assert.equal(planTermPrice({ interval: "Yearly", monthlyBasePrice: 8, annualPrice: 0 }), 0)
})

test("branding permits only explicit origins and constrained legacy paths", () => {
  assert.equal(isPaletteColor("#aabbcc80"), true)
  assert.equal(isPaletteColor("#abc"), false)
  assert.equal(safeBrandAsset("/assets/icon.svg"), env.apiBase + "/assets/icon.svg")
  assert.equal(safeBrandAsset("https://assets.example.test/a.png"), "https://assets.example.test/a.png")
  for (const url of ["//invalid.test/path", "https://assets.example.test.invalid.test/a.png",
    "https://user@assets.example.test/a.png", "data:text/plain,ignored", "/uploads/tenanttheme/bad",
    "/../escape", "/%2e%2e/escape", "/foo bar"]) assert.equal(safeBrandAsset(url), undefined)
})

test("audit counters combine named and numeric keys, and 503 health remains inspectable", async () => {
  globalThis.fetch = async () => ok({ eventsBySeverity: { 5: 2, Error: 3 } })
  const totals = await getAuditSummary()
  assert.deepEqual(totals.eventsBySeverity, { Error: 5 })
  assert.deepEqual(totals.eventsByType, {})
  const probe = { status: "Unhealthy", results: [{ name: "dependency", status: "Unhealthy", durationMs: 5 }] }
  globalThis.fetch = async (url, init) => {
    assert.equal(url, env.apiBase + "/health/ready")
    assert.equal(new Headers(init.headers).has("Authorization"), false)
    return Response.json(probe, { status: 503 })
  }
  assert.deepEqual(await getReadiness(), probe)
})

test("one cancelled request does not reject the shared token rotation for another caller", async () => {
  beginSession("alpha", token("same"), "local")
  const user = new AbortController()
  let finish
  let start
  const started = new Promise(resolve => { start = resolve })
  let rotations = 0
  globalThis.fetch = async (url, init) => {
    if (url.endsWith("/refresh")) {
      rotations++
      start()
      return new Promise(resolve => { finish = resolve })
    }
    if (init.headers.get("Authorization") === "Bearer " + token("same", 2)) return ok("ok")
    return new Response(null, { status: 401 })
  }
  const first = apiFetch("/a", { signal: user.signal })
  const second = apiFetch("/b")
  await started
  user.abort()
  await assert.rejects(first, { name: "AbortError" })
  assert.equal(tokenStore.getAccessToken(), token("same"))
  finish(ok({ token: token("same", 2), refreshToken: "rotated" }))
  assert.equal(await second, "ok")
  assert.equal(rotations, 1)
})

test("late rotation after sign-out cannot overwrite a new identity", async () => {
  beginSession("alpha", token("before"), "local")
  let finish, start
  const started = new Promise(resolve => { start = resolve })
  globalThis.fetch = async url => {
    if (!url.endsWith("/refresh")) return new Response(null, { status: 401 })
    start()
    return new Promise(resolve => { finish = resolve })
  }
  const pending = apiFetch("/a")
  await started
  tokenStore.clear()
  beginSession("beta", token("after"), "replacement")
  finish(ok({ token: token("before", 2), refreshToken: "stale" }))
  await assert.rejects(pending, { name: "AbortError" })
  assert.equal(tokenStore.getAccessToken(), token("after"))
  assert.equal(tokenStore.getRefreshToken(), "replacement")
})

test("problem details, content negotiation and final response headers are preserved", async () => {
  globalThis.fetch = async () => Response.json({
    code: "input.invalid", reason: "reason", detail: "detail", errors: { Name: ["required"] },
  }, { status: 422, headers: { "Content-Type": "application/problem+json" } })
  await assert.rejects(apiFetch("/validation"), error => {
    assert.equal(error.status, 422)
    assert.equal(error.problem.code, "input.invalid")
    assert.equal(error.problem.reason, "reason")
    assert.equal(error.message, "required")
    return true
  })
  let observed
  globalThis.fetch = async (_url, init) => {
    assert.equal(init.headers.get("content-type"), "text/plain")
    return new Response("plain", { headers: { "Content-Type": "text/plain", ETag: "opaque" } })
  }
  const result = await apiFetch("/plain", {
    method: "POST", body: "abc", headers: { "content-type": "text/plain" },
    onResponse: response => { observed = response.headers.get("ETag") },
  })
  assert.equal(result, undefined)
  assert.equal(observed, "opaque")
})

test("a replayed 401 terminates the account once and leaves tenant preference intact", async () => {
  beginSession("alpha", token("one"), "local")
  tokenStore.setPermissions(["Permissions.Tenants.View"])
  let attempts = 0, rotations = 0
  globalThis.fetch = async url => {
    if (url.endsWith("/refresh")) {
      rotations++
      return ok({ token: token("one", 1), refreshToken: "rotated" })
    }
    attempts++
    return new Response(null, { status: 401 })
  }
  await assert.rejects(apiFetch("/denied"), { status: 401 })
  assert.equal(attempts, 2)
  assert.equal(rotations, 1)
  assert.equal(tokenStore.getAccessToken(), null)
  assert.equal(tokenStore.getTenant(), "alpha")
  assert.deepEqual(tokenStore.getPermissions(), [])
})
