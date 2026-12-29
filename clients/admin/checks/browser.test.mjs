// Production-mode browser checks. Routes are handled inside this process.
import assert from "node:assert/strict"
import { randomUUID } from "node:crypto"
import { readFileSync, existsSync } from "node:fs"
import { fileURLToPath } from "node:url"
import { build } from "vite"
import react from "@vitejs/plugin-react"
import tailwind from "@tailwindcss/vite"
import { chromium } from "playwright"

const root = fileURLToPath(new URL("../", import.meta.url))
const output = await build({
  root, configFile: false, logLevel: "error", envFile: false, plugins: [react(), tailwind()],
  resolve: { alias: { "@": root + "src" } },
  build: { write: false, copyPublicDir: false },
})
const assets = new Map(output.output.map(asset => ["/" + asset.fileName, asset.code ?? asset.source]))
assert.ok(assets.has("/index.html"))
assert(![...assets.keys()].some(path => /login\.demo-accounts|demo-accounts-dialog/.test(path)))
const local = "http://127.0.0.1:9187"
const executablePath = process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE
const browser = await chromium.launch({
  headless: true, executablePath,
  channel: executablePath || existsSync(chromium.executablePath()) ? undefined : "chrome",
})
const diagnostics = []
const key = "GhaylStack.admin."
const endpoint = "/api/v1"
const json = body => ({ json: body })
const claims = { sub: "browser-test", name: "Test تشغيل", tenant: "alpha" }
const accessToken = "test." + Buffer.from(JSON.stringify(claims)).toString("base64url") + ".local"
const auth = { accessToken, refreshToken: randomUUID() }
const record = []
let grants = ["Permissions.Sessions.View", "Permissions.Files.Upload"]
let deployment = {}
let failRotation = false
let denied = false
let omitArabic = false
const avatar = readFileSync(root + "public/logo-ghaylstack.png")
let avatarUrl = null
let rejectUpload = true
const uploadSteps = []
const now = "2026-01-01T08:00:00Z"
const tenant = { id: "beta", name: "Tenant B", adminEmail: "admin@tenant-b.test", plan: "starter",
  isActive: true, validUpto: "2027-03-24T00:00:00Z", expiryState: "Active" }
const user = { id: "one", firstName: "Member", email: "member@tenant-b.test", isActive: true, emailConfirmed: true }
const plan = { id: "starter-id", key: "starter", name: "Annual", currency: "OMR",
  monthlyBasePrice: 6, interval: "Yearly", annualPrice: null, isActive: true, overageRates: {} }
const role = { id: "staff", name: "Staff", permissions: ["Permissions.Users.View", "Permissions.Other.View"] }
const invoice = { id: "inv", invoiceNumber: "INV-1", tenantId: "beta", periodYear: 2026,
  periodMonth: 1, currency: "OMR", subtotalAmount: 72, createdAtUtc: now, status: "Draft",
  purpose: "Subscription", lineItems: [{ id: "l1", description: "Term", kind: "BaseFee", quantity: 1, unitPrice: 72, amount: 72 }] }
const audit = { id: "evt", eventType: 2, severity: 5, userId: "one", tenantId: "beta", occurredAtUtc: now,
  receivedAtUtc: now, source: "test", tags: 0, correlationId: "event-id", payload: { test: true } }
const webhook = { id: "hook", url: "https://receiver.example.test/", events: ["tenant.created"], isActive: true, createdAtUtc: now }
const palette = { primary: "#2563EB", secondary: "#0F172A", tertiary: "#6366F1", background: "#F8FAFC",
  surface: "#FFFFFF", error: "#DC2626", warning: "#F59E0B", success: "#16A34A", info: "#0284C7" }
const availableGrants = [
  "Tenants.View", "Tenants.Create", "Tenants.Update", "Tenants.UpgradeSubscription", "Tenants.ViewTheme", "Tenants.UpdateTheme",
  "Users.View", "Users.Create", "Users.Update", "Users.ManageRoles", "Users.Impersonate", "Impersonation.View", "Impersonation.Revoke",
  "Roles.View", "Roles.Create", "Roles.Update", "Roles.Delete", "Sessions.View", "Sessions.ViewAll", "Sessions.RevokeAll",
  "Billing.View", "Billing.Manage", "Webhooks.View", "Webhooks.Create", "Webhooks.Test", "Webhooks.Delete",
  "AuditTrails.View", "AuditTrails.ViewCrossTenant", "Notifications.Inbox.View", "Notifications.Inbox.MarkRead", "Files.Upload",
].map(item => "Permissions." + item)
function paged(items, pageNumber = 1, hasNext = false) {
  return json({ items, pageNumber, totalPages: hasNext ? pageNumber + 1 : pageNumber, pageSize: items.length,
    totalCount: items.length, hasPrevious: pageNumber > 1, hasNext })
}
const types = { css: "text/css", js: "text/javascript", svg: "image/svg+xml", png: "image/png", woff2: "font/woff2", html: "text/html" }

async function fixture(request, path) {
  if (path === "/config.json") return json({ defaultTenant: "alpha", ...deployment })
  if (path.startsWith("/realtime/")) return { status: 404 }
  if (path === "/health/live") return { status: 200, body: "Healthy" }
  if (path === "/health/ready") return { status: 503, json: {
    status: "Degraded", results: [{ name: "Storage", status: "Degraded", durationMs: 7 }],
  } }
  if (path === "/storage/upload") {
    const headers = request.headers()
    assert.equal(request.method(), "PUT")
    assert.equal(headers["x-storage-intent"], "avatar")
    assert.equal(headers.authorization, undefined)
    assert.equal(headers.tenant, undefined)
    assert.equal(headers["x-ghayl-app"], undefined)
    assert(request.postDataBuffer()?.equals(avatar))
    uploadSteps.push("put")
    return { status: rejectUpload ? 403 : 204 }
  }
  if (path.startsWith(endpoint)) {
    const op = path.slice(endpoint.length)
    record.push(op)
    if (op === "/identity/token/issue") {
      assert.equal(request.headers()["x-ghayl-app"], "admin")
      assert.equal(request.headers().authorization, undefined)
      const data = request.postDataJSON()
      if (!data.twoFactorCode) return { status: 401, json: { code: "Identity.TwoFactorRequired" } }
      if (data.twoFactorCode !== "345678") return { status: 401, json: { code: "Identity.TwoFactorInvalid" } }
      return json(auth)
    }
    if (op === "/identity/token/refresh") return failRotation
      ? { status: 401, json: { title: "Rejected" } } : json({ token: accessToken, refreshToken: randomUUID() })
    if (op === "/identity/permissions") return denied ? { status: 503, json: { title: "Unavailable" } } : json(grants)
    if (op === "/notifications/unread-count") return json(0)
    if (op === "/notifications/") return json([])
    if (op === "/identity/sessions/me") return json([])
    if (op === "/identity/users/one/roles") return json([])
    if (op === "/identity/users/search") return paged([user])
    if (op === "/identity/users/one") return json(user)
    if (op === "/identity/users/one/sessions") return json([])
    if (op === "/identity/roles") return json({ items: [role] })
    if (op === "/identity/roles/staff") return json(role)
    if (op === "/identity/staff/permissions") {
      if (request.method() === "PUT") {
        assert.ok(request.postDataJSON().permissions.includes("Permissions.Other.View"))
        return json(role.id)
      }
      return json(role)
    }
    if (op === "/identity/impersonation/grants") return json([])
    if (op === "/identity/impersonation/start") {
      assert.deepEqual(request.postDataJSON(), { targetUserId: "one", targetTenantId: "beta", reason: "test session", durationMinutes: 15 })
      return json({ accessToken: "test/+value", accessTokenExpiresAt: now, impersonatedTenantId: "beta" })
    }
    if (op === "/tenants/") return paged([tenant])
    if (op === "/tenants/beta/status") return json(tenant)
    if (op === "/tenants/beta/provisioning") return { status: 404 }
    if (op === "/tenants/theme") {
      assert.equal(request.headers().tenant, "beta")
      if (request.method() === "PUT") {
        const payload = request.postDataJSON()
        assert.equal(payload.lightPalette.primary, "#abcdef")
        assert.equal(payload.darkPalette.primary, "#38BDF8")
        assert.equal(payload.layout.defaultElevation, 1)
        return { status: 204 }
      }
      return json({ lightPalette: palette, darkPalette: palette, isDefault: true, hasStoredTheme: false,
        brandAssets: {}, typography: { fontFamily: "Figtree" }, layout: { defaultElevation: 1 } })
    }
    if (op === "/billing/plans") return json([plan])
    if (op === "/billing/invoices") return paged([invoice, { ...invoice, id: "usd", invoiceNumber: "INV-2", currency: "USD", subtotalAmount: 20 }])
    if (op === "/billing/invoices/inv") return json(invoice)
    if (op === "/billing/invoices/inv/pdf") {
      assert.equal(request.headers().accept, "application/pdf")
      assert.equal(request.headers().authorization, "Bearer " + accessToken)
      assert.equal(request.headers().tenant, "alpha")
      return { contentType: "application/pdf", body: "%PDF-1.7\n%%EOF" }
    }
    if (op === "/billing/wallet/topup-requests") return paged([{ id: "top", status: "Pending", currency: "OMR", amount: 3, tenantId: "beta", createdAtUtc: now }])
    if (op === "/audits/") return paged([audit])
    if (op === "/audits/evt") return json(audit)
    if (op === "/audits/summary") return json({ eventsByType: { 2: 1 }, eventsBySeverity: { Error: 1 } })
    if (op === "/webhooks/subscriptions") {
      const query = new URL(request.url()).searchParams
      return query.get("pageSize") === "25" && query.get("pageNumber") === "1"
        ? paged([{ ...webhook, id: "first" }], 1, true) : paged([webhook])
    }
    if (op === "/webhooks/subscriptions/hook/deliveries") return paged([])
    if (op === "/webhooks/subscriptions/hook/test") return json({ success: false })
    if (op === "/files/upload-url") {
      uploadSteps.push("reserve")
      assert.deepEqual(request.postDataJSON(), {
        ownerType: "User", ownerId: "browser-test", visibility: "Public", category: "Image",
        fileName: "portrait.png", contentType: "image/png", sizeBytes: avatar.length,
      })
      return json({ fileAssetId: "avatar", uploadUrl: local + "/storage/upload?sig=short-lived",
        requiredHeaders: { "x-storage-intent": "avatar", "Content-Type": "image/png" } })
    }
    if (op === "/files/avatar/finalize") {
      uploadSteps.push("finalize")
      return json({ id: "avatar", publicUrl: local + "/storage/upload?sig=short-lived" })
    }
    if (op === "/files/avatar") {
      uploadSteps.push("metadata")
      return json({ id: "avatar", publicUrl: "/logo-ghaylstack.png" })
    }
    if (op === "/identity/profile/image") {
      assert.equal(request.method(), "PUT")
      avatarUrl = request.postDataJSON().imageUrl
      assert.equal(avatarUrl, uploadSteps.at(-1) === "save" ? null : "/logo-ghaylstack.png")
      uploadSteps.push(avatarUrl ? "save" : "remove")
      return { status: 204 }
    }
    if (op === "/identity/profile") {
      if (request.method() === "PUT") return { status: 204 }
      return json({ id: "browser-test", imageUrl: avatarUrl, firstName: "Test", lastName: "تشغيل", phoneNumber: null, isActive: true, emailConfirmed: true })
    }
    diagnostics.push("Unexpected API route " + op)
    return { status: 404 }
  }
  if (omitArabic && path.includes("/ar-OM-")) return { status: 503 }
  const file = path.match(/^\/(?:fonts\/[a-zA-Z0-9._-]+|logo-ghaylstack\.(?:png|svg))$/)
  const target = file || assets.has(path) ? path : "/index.html"
  return { contentType: types[target.split(".").pop()], body: file ? readFileSync(root + "public" + target) : assets.get(target) }
}

async function open(width, height, theme) {
  const context = await browser.newContext({ viewport: { width, height }, colorScheme: theme, locale: "en-US", serviceWorkers: "block" })
  const page = await context.newPage()
  page.setDefaultTimeout(7500)
  page.on("pageerror", error => diagnostics.push(error.message))
  await page.route("**/*", async route => {
    const url = new URL(route.request().url())
    if (url.origin !== local) {
      diagnostics.push("External request prevented")
      return route.abort()
    }
    try {
      return await route.fulfill(await fixture(route.request(), url.pathname))
    } catch (error) {
      diagnostics.push(error.message)
      return route.abort()
    }
  })
  return page
}

async function shot(page, name) {
  if (process.argv.includes("--screenshots")) await page.screenshot({ path: root + "checks/" + name + ".png" })
}
try {
  for (const [width, height, theme, locale] of [[1440, 720, "light", "en-US"], [1440, 720, "dark", "ar-OM"], [390, 500, "light", "ar-OM"]]) {
    const page = await open(width, height, theme)
    await page.goto(local + "/login?culture=" + locale)
    await page.locator("#password").waitFor()
    await page.evaluate(() => document.fonts.ready)
    const metrics = await page.evaluate(() => ({
      width: document.querySelector(".ghayl-auth-card").offsetWidth,
      font: getComputedStyle(document.documentElement).fontFamily,
      heading: getComputedStyle(document.querySelector("h1")).fontSize,
      fields: ["tenant", "email", "password"].map(id => document.getElementById(id).offsetHeight),
      scroll: document.documentElement.scrollHeight,
      direction: document.documentElement.dir, locale: document.documentElement.lang,
      theme: getComputedStyle(document.documentElement).colorScheme,
    }))
    console.log("Sign-in", width, locale, metrics)
    assert.equal(metrics.locale, locale)
    assert.equal(metrics.theme, theme)
    assert.equal(metrics.direction, locale.startsWith("ar") ? "rtl" : "ltr")
    assert.ok(metrics.font.includes(locale.startsWith("ar") ? "Tajawal" : "Figtree"))
    assert.equal(metrics.heading, "22px")
    assert.deepEqual(metrics.fields, [44, 44, 44])
    if (width === 1440) {
      assert.equal(metrics.width, 420)
      assert.equal(metrics.scroll, height)
    }
    assert.equal(await page.locator("form button[type=submit]").count(), 1)
    await shot(page, "login-" + width + "-" + locale)
    await page.locator("button[type=submit]").scrollIntoViewIfNeeded()
    await page.close()
  }

  const page = await open(1200, 760, "dark")
  await page.goto(local + "/login")
  await page.locator("#email").fill("browser@example.test")
  await page.locator("#password").fill(randomUUID())
  await page.locator("button[type=submit]").click()
  await page.locator("#twoFactorCode").fill("000000")
  assert(!record.includes("/identity/permissions"))
  await page.locator("button[type=submit]").click()
  await page.locator("#login-error").waitFor()
  await page.locator("#twoFactorCode").fill("345678")
  await page.locator("button[type=submit]").click()
  await page.locator("aside").waitFor()
  assert.equal(record.filter(op => op === "/identity/permissions").length, 1)
  await shot(page, "overview")
  await page.getByRole("button", { name: "Language", exact: true }).click()
  await page.getByRole("menuitem").first().click()
  await page.locator("html[dir=rtl]").waitFor()
  await page.waitForFunction(() => document.documentElement.lang === "ar-OM")
  const rail = await page.locator("aside").boundingBox()
  assert(rail.x > 800)
  await page.goto(local + "/users")
  await page.locator("main .empty").waitFor()
  assert(!record.includes("/identity/users/search"))
  assert.equal(await page.locator("aside a[href='/users']").count(), 0)
  await page.goto(local + "/settings")
  await page.locator("main input[type=file]").waitFor()
  await page.goto(local + "/settings/security")
  await page.locator("main section button").first().click()
  await page.locator("[role=dialog]").waitFor()
  await page.keyboard.press("Escape")
  await page.locator("[role=dialog]").waitFor({state:"hidden"})
  await page.goto(local + "/settings/sessions")
  await page.locator(".badge").first().waitFor()
  await page.goto(local + "/settings/appearance")
  await page.locator("main button").first().click()
  assert.equal(await page.evaluate(() => document.documentElement.classList.contains("dark")), false)
  grants = ["Permissions.Users.View"]
  await page.evaluate(name => localStorage.removeItem(name + "permissions"), key)
  await page.goto(local + "/users?culture=en-US")
  await page.getByRole("searchbox").waitFor()
  assert.equal(await page.getByRole("button", { name: "New user" }).count(), 0)
  await page.goto(local + "/users/one")
  await page.getByRole("heading", { name: "Member" }).waitFor()
  assert(!record.includes("/identity/users/one/sessions"))
  await page.evaluate(name => localStorage.removeItem(name + "permissions"), key)
  await page.close()
  assert.deepEqual(diagnostics, [])
  console.log("Login challenge, permission hydration and RTL navigation passed")
  grants = availableGrants
  const routes = {
    "/": ".stat-strip",
    "/tenants": "a[href='/tenants/beta']",
    "/tenants/beta": "#color-primary",
    "/users": "a[href='/users/one']",
    "/users/one": ".facts",
    "/roles": "a[href='/roles/staff']",
    "/roles/staff": "input[type=checkbox]",
    "/impersonation": ".stat-strip",
    "/billing": "a[href='/billing/invoices/inv']",
    "/billing/plans": "article .money",
    "/billing/invoices/inv": "table",
    "/billing/topups": "table",
    "/audits": "table button",
    "/webhooks": "a[href='/webhooks/hook']",
    "/webhooks/hook": ".empty",
    "/health": ".stat-strip",
    "/notifications": ".empty",
    "/settings/profile": "input[type=file]",
    "/settings/security": "button",
    "/settings/sessions": ".badge",
    "/settings/appearance": "button",
  }
  for (const [locale, width, height, theme] of [["en-US", 1280, 800, "light"], ["ar-OM", 390, 740, "dark"]]) {
    const client = await open(width, height, theme)
    await client.goto(local + "/login")
    await client.evaluate(({ key, auth, grants }) => {
      for (const [name, value] of Object.entries(auth)) localStorage.setItem(key + name, value)
      localStorage.setItem(key + "tenant", "alpha")
      localStorage.setItem(key + "permissions", JSON.stringify(grants))
      window.open = (url, target, features) => { window.lastHandoff = { url, target, features }; return null }
    }, { key, auth, grants })
    await client.addInitScript(() => {
      window.open = (url, target, features) => { window.lastHandoff = { url, target, features }; return null }
    })
    for (const [path, selector] of Object.entries(routes)) {
      console.log("Checking", locale, path)
      await client.goto(local + path + "?culture=" + locale)
      await client.locator("#main " + selector).first().waitFor()
      await client.evaluate(() => document.fonts.ready)
      assert.equal(await client.locator("html").getAttribute("lang"), locale)
      assert.equal(await client.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1), false, path + " horizontal overflow")
      assert(!(await client.locator("#main").innerText()).includes("{{"))
      if (["/tenants", "/tenants/beta", "/billing", "/roles/staff", "/"].includes(path)) {
        await shot(client, locale + "-" + (path.slice(1).replaceAll("/", "-") || "home"))
      }
      if (path === "/billing") {
        assert.equal(await client.locator(".stat-strip .money[data-currency=OMR]").first().innerText(), "OMR 72.000")
        assert.equal(await client.locator(".stat-strip .money[data-currency=USD]").count(), 1)
      }
      if (locale === "ar-OM") continue
      if (path === "/tenants") {
        await client.getByRole("button", { name: "New tenant" }).click()
        await client.locator("#ct-name").fill("  Team  One!! ")
        assert.equal(await client.locator("#ct-id").inputValue(), "team-one")
        assert(await client.locator("#ct-id").evaluate(input => input.readOnly))
        await client.getByRole("button", { name: "Generate strong password" }).click()
        assert((await client.locator("#ct-password").inputValue()).length >= 12)
        assert.equal(await client.locator("#ct-password").getAttribute("type"), "text")
        await client.locator("#ct-plan").click()
        await client.getByRole("menuitem", { name: "Annual", exact: true }).click()
        assert.equal(await client.locator("#ct-plan").innerText(), "Annual")
        await client.locator("#ct-password").fill("")
        await shot(client, "registration")
        await client.keyboard.press("Escape")
        await client.locator("[role=dialog]").waitFor({ state: "hidden" })
      }
      if (path === "/tenants/beta") {
        const save = client.getByRole("button", { name: "Save branding" })
        assert(await save.isDisabled())
        await client.locator("#color-primary").fill("#abcdef")
        await save.click()
        await client.waitForFunction(() => document.querySelector("#color-primary")?.value === "#2563EB")
        await client.getByRole("button", { name: "Impersonate user" }).click()
        await client.getByRole("button", { name: /Member/ }).click()
        await client.locator("[role=dialog] textarea").fill("  test session  ")
        await client.getByRole("button", { name: "Start 15-min impersonation" }).click()
        await client.waitForFunction(() => !!window.lastHandoff)
        const handoff = await client.evaluate(() => window.lastHandoff)
        assert.equal(handoff.features, "noopener,noreferrer")
        assert.equal(handoff.target, "_blank")
        const hash = new URL(handoff.url).hash
        assert.equal(hash.split("?")[0], "#impersonate")
        const fields = new URLSearchParams(hash.split("?")[1])
        assert.deepEqual([...fields.keys()].sort(), ["expiresAt", "locale", "tenant", "token"])
        assert.equal(fields.get("token"), "test/+value")
        assert.equal(fields.get("locale"), "en-US")
        assert.equal(fields.get("tenant"), "beta")
        assert.equal(await client.evaluate(key => localStorage.getItem(key + "accessToken"), key), accessToken)
      }
      if (path === "/roles/staff") {
        await client.getByRole("button", { name: "Clear all", exact: true }).first().click()
        await client.getByRole("button", { name: "Save permissions" }).click()
        await client.getByText("Permissions updated", { exact: true }).waitFor()
      }
      if (path === "/billing/invoices/inv") {
        const download = client.waitForEvent("download")
        await client.getByRole("button", { name: "Download PDF" }).click()
        const payload = await download
        assert.equal(payload.suggestedFilename(), "INV-1.pdf")
        assert.equal(await payload.failure(), null)
      }
      if (path === "/billing/plans") {
        await client.getByRole("button", { name: "Edit Annual" }).click()
        assert(await client.locator("#plan-currency").isDisabled())
        assert(await client.locator("#plan-key").isDisabled())
        assert.equal(await client.locator("#plan-price").getAttribute("step"), "0.001")
        await client.getByRole("button", { name: "Billing interval", exact: true }).click()
        await client.getByRole("menuitem", { name: "Monthly", exact: true }).click()
        assert.equal(await client.locator("#plan-interval").innerText(), "Monthly")
        assert.equal(await client.locator("#plan-annual").count(), 0)
      }
      if (path === "/settings/profile") {
        const picker = client.locator("main input[type=file]")
        const portrait = { name: "portrait.png", mimeType: "image/png", buffer: avatar }
        await picker.setInputFiles({ ...portrait, name: "invalid" })
        await client.locator("main [role=alert]").waitFor()
        assert.deepEqual(uploadSteps, [])
        await picker.setInputFiles(portrait)
        await client.locator("main [role=alert]").filter({ hasText: "403" }).waitFor()
        assert.deepEqual(uploadSteps, ["reserve", "put"])
        rejectUpload = false
        await picker.setInputFiles(portrait)
        const picture = client.locator(".profile-trigger img")
        await picture.waitFor()
        assert.equal(await picture.getAttribute("src"), "/logo-ghaylstack.png")
        assert.deepEqual(uploadSteps.slice(2), ["reserve", "put", "finalize", "metadata", "save"])
        await client.getByRole("button", { name: "Remove", exact: true }).click()
        await picture.waitFor({ state: "hidden" })
        assert.equal(uploadSteps.at(-1), "remove")
      }
      if (path === "/audits") {
        await client.locator("table button").first().click()
        await client.locator("[role=dialog] pre").waitFor()
        await client.keyboard.press("Escape")
      }
    }
    await client.close()
  }
  assert.deepEqual(diagnostics, [])
  console.log("Desktop and mobile route inventory, permissions, tenant handoff, branding, role edits and billing passed")

  async function seed(client, credentials = auth, permissions = grants) {
    await client.goto(local + "/login")
    await client.locator("#tenant").waitFor()
    await client.evaluate(({ key, credentials, permissions }) => {
      for (const [name, value] of Object.entries(credentials)) localStorage.setItem(key + name, value)
      localStorage.setItem(key + "tenant", "alpha")
      if (permissions) localStorage.setItem(key + "permissions", JSON.stringify(permissions))
    }, { key, credentials, permissions })
  }
  const observer = await open(1000, 780, "light")
  // Keep the broader stored snapshot. The server grants this viewer read-only access.
  let observerLookups = 0
  await observer.route("**/api/v1/identity/permissions", route => {
    observerLookups++
    return route.fulfill({ json: ["Permissions.Billing.View"] })
  })
  await seed(observer, auth, ["Permissions.Billing.View", "Permissions.Billing.Manage"])
  await observer.goto(local + "/billing/invoices/inv")
  await observer.locator("main table").waitFor()
  assert.equal(observerLookups, 1)
  assert.equal(await observer.getByRole("button", { name: "Download PDF" }).count(), 0)
  assert.equal(record.filter(op => op === "/billing/invoices/inv/pdf").length, 1)
  await observer.close()
  console.log("Avatar storage workflow, protected PDF request and billing read-only gate passed")
  const jwt = values => "test." + Buffer.from(JSON.stringify(values)).toString("base64url") + ".local"
  const expired = { ...auth, accessToken: jwt({ ...claims, exp: 1 }) }
  const restored = await open(1100, 740, "light")
  await seed(restored, expired)
  const beforeRestore = record.filter(value => value === "/identity/token/refresh").length
  await restored.goto(local + "/tenants")
  await restored.locator("a[href='/tenants/beta']").waitFor()
  assert.equal(record.filter(value => value === "/identity/token/refresh").length, beforeRestore + 1)
  const peer = await restored.context().newPage()
  await peer.route("**/*", route => route.fulfill({ contentType: "text/html", body: "<title>Storage peer</title>" }))
  await peer.goto(local + "/peer")
  const beforeRotation = record.filter(value => value === "/tenants/").length
  await peer.evaluate(({ key, value }) => localStorage.setItem(key + "accessToken", value),
    { key, value: jwt({ ...claims, nonce: 1 }) })
  await restored.locator("a[href='/tenants/beta']").waitFor()
  assert.equal(record.filter(value => value === "/tenants/").length, beforeRotation)
  grants = []
  await peer.evaluate(({ key, value }) => localStorage.setItem(key + "accessToken", value),
    { key, value: jwt({ ...claims, sub: "another", name: "Second" }) })
  await restored.locator("#main .empty").waitFor()
  assert.equal(await restored.locator("a[href='/tenants/beta']").count(), 0)
  await peer.evaluate(() => localStorage.clear())
  await restored.locator("#password").waitFor()
  await peer.close()
  await restored.close()

  const failure = await open(1200, 780, "dark")
  await seed(failure, expired)
  failRotation = true
  await failure.goto(local + "/")
  await failure.locator("#password").waitFor()
  assert.equal(await failure.evaluate(key => localStorage.getItem(key + "accessToken"), key), null)
  await seed(failure)
  await failure.goto(local + "/")
  const beforeOptional = record.filter(value => value === "/identity/token/refresh").length
  await failure.getByRole("button", { name: "Language", exact: true }).click()
  await failure.getByRole("menuitem").first().click()
  await failure.locator("html[dir=rtl]").waitFor()
  await failure.waitForResponse(request => request.url().endsWith("/identity/token/refresh"))
  assert.equal(record.filter(value => value === "/identity/token/refresh").length, beforeOptional + 1)
  assert.equal(await failure.evaluate(key => localStorage.getItem(key + "accessToken"), key), accessToken)
  assert.equal(await failure.evaluate(key => localStorage.getItem(key + "lng"), key), "ar-OM")
  await failure.close()
  failRotation = false

  denied = true
  const denial = await open(1000, 720, "light")
  await seed(denial, auth, null)
  const beforeDenial = record.filter(value => value === "/tenants/").length
  await denial.goto(local + "/tenants")
  await denial.locator("#main .empty").waitFor()
  assert.equal(record.filter(value => value === "/tenants/").length, beforeDenial)
  await denial.close()
  denied = false

  const malformed = await open(480, 660, "dark")
  const baseline = record.length
  for (const path of ["/reset-password", "/confirm-email"]) {
    await malformed.goto(local + path + "?culture=ar-OM")
    await malformed.locator("[role=alert]").first().waitFor()
  }
  assert.equal(record.length, baseline)
  await malformed.close()
  console.log("Refresh, permissions denial, cross-tab identity, optional language rotation and malformed links passed")

  assert.ok([...assets.keys()].some(name => name.includes("/ar-OM-")))
  omitArabic = true
  const englishFallback = await open(1200, 740, "light")
  await englishFallback.goto(local + "/login?culture=ar-OM")
  await englishFallback.getByRole("heading", { name: "Welcome back" }).waitFor()
  assert.equal(await englishFallback.locator("html").getAttribute("dir"), "ltr")
  assert.equal(await englishFallback.locator("html").getAttribute("lang"), "en-US")
  await englishFallback.close()
  omitArabic = false
  console.log("Arabic bundle failure falls back to English before first paint")

  deployment = { inactivityIdleMs: 1300, inactivityWarningMs: 2400 }
  const idle = await open(1100, 740, "light")
  await seed(idle)
  await idle.goto(local + "/")
  const clock = idle.locator("[role=timer]")
  await clock.waitFor()
  await idle.mouse.move(230, 130)
  await idle.keyboard.press("Tab")
  assert(await clock.isVisible())
  await idle.getByRole("button", { name: "I'm here" }).click()
  await clock.waitFor({ state: "hidden" })
  await clock.waitFor()
  await idle.locator("#password").waitFor()
  assert((await idle.locator("main").innerText()).includes("inactivity"))
  await idle.reload()
  await idle.locator("#password").waitFor()
  assert(!(await idle.locator("main").innerText()).includes("inactivity"))
  await idle.close()
  assert.deepEqual(diagnostics, [])
  console.log("Inactivity warning, explicit continuation, expiry and one-time notice passed")
} finally {
  if (diagnostics.length) console.error(diagnostics)
  await browser.close()
}
