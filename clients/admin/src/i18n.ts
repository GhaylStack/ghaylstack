import i18n from "i18next"
import { initReactI18next } from "react-i18next"
import { missingKeyFallback } from "@/lib/i18n-fallback"
import { regionalNumber } from "@/lib/regional"
import common from "./locales/en-US/common.json"
import nav from "./locales/en-US/nav.json"
import auth from "./locales/en-US/auth.json"
import notifications from "./locales/en-US/notifications.json"
import dashboard from "./locales/en-US/dashboard.json"

export const SUPPORTED = ["en-US", "ar-OM"] as const
const base = { common, nav, auth, notifications, dashboard }
const bundles = {
  audits: () => import("./locales/en-US/audits.json"),
  billing: () => import("./locales/en-US/billing.json"),
  health: () => import("./locales/en-US/health.json"),
  impersonation: () => import("./locales/en-US/impersonation.json"),
  roles: () => import("./locales/en-US/roles.json"),
  sessions: () => import("./locales/en-US/sessions.json"),
  settings: () => import("./locales/en-US/settings.json"),
  tenants: () => import("./locales/en-US/tenants.json"),
  users: () => import("./locales/en-US/users.json"),
  webhooks: () => import("./locales/en-US/webhooks.json"),
}
export type LazyNamespace = keyof typeof bundles
export type Catalogs = typeof base & {
  [K in LazyNamespace]: Awaited<ReturnType<typeof bundles[K]>>["default"]
}

type Locale = (typeof SUPPORTED)[number]
const languagePreference = "GhaylStack.admin.lng"
const inFlight = new Map<string, Promise<void>>()
let revision = 0

function canonical(value?: string | null): Locale | undefined {
  switch (value?.trim().split(/[-_]/)[0]?.toLowerCase()) {
    case "en": return "en-US"
    case "ar": return "ar-OM"
  }
}

function detect(deploymentDefault: string) {
  const query = new URLSearchParams(location.search).get("culture")
  let saved
  try { saved = localStorage.getItem(languagePreference) } catch { /* Storage is optional. */ }
  return [query, saved, navigator.language, ...navigator.languages, deploymentDefault].map(canonical).find(Boolean) ?? "en-US"
}

function shared(name: string, load: () => Promise<void>) {
  const active = inFlight.get(name)
  if (active) return active
  const request = load().finally(() => inFlight.delete(name))
  inFlight.set(name, request)
  return request
}

export async function loadNamespaces(namespaces: readonly LazyNamespace[]) {
  await Promise.all(namespaces.map(ns => shared(ns, async () => {
    if (i18n.hasResourceBundle("en-US", ns)) return
    const values = await bundles[ns]()
    i18n.addResourceBundle("en-US", ns, values.default)
  })))
}

async function loadArabic() {
  if (i18n.hasResourceBundle("ar-OM", "common")) return
  const catalog = (await import("./locales/ar-OM")).default
  for (const key of [...Object.keys(base), ...Object.keys(bundles)]) {
    if (!Object.hasOwn(catalog, key)) throw new Error("Missing translation namespace")
  }
  for (const [key, value] of Object.entries(catalog)) i18n.addResourceBundle("ar-OM", key, value)
}

function mirror(locale: Locale) {
  const root = document.documentElement
  root.lang = locale
  root.dir = locale === "ar-OM" ? "rtl" : "ltr"
}

export async function changeLanguage(lng: string): Promise<boolean> {
  const turn = ++revision
  const next = canonical(lng)
  if (!next) return false
  try {
    if (next === "ar-OM") await shared(next, loadArabic)
    if (turn !== revision) return false
    await i18n.changeLanguage(next)
    if (turn !== revision) return false
    mirror(next)
    try { localStorage.setItem(languagePreference, next) } catch { /* Session-only preference. */ }
    return true
  } catch {
    return false
  }
}

export async function initI18n(deploymentDefault: string) {
  const locale = detect(deploymentDefault)
  await i18n.use(initReactI18next).init({
    supportedLngs: [...SUPPORTED],
    load: "currentOnly",
    resources: { "en-US": base },
    defaultNS: "common",
    ns: Object.keys(base),
    keySeparator: false,
    lng: "en-US",
    fallbackLng: "en-US",
    parseMissingKeyHandler: missingKeyFallback,
    interpolation: { escapeValue: false },
    react: { useSuspense: false },
  })
  i18n.services.formatter?.add("number", (value, lng) => regionalNumber(Number(value), lng))
  if (!(await changeLanguage(locale))) mirror("en-US")
}

export default i18n
