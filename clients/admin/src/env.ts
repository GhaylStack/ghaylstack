import { configureRegional, type RegionalSettings } from "@/lib/regional"

interface Runtime {
  apiBase: string
  dashboardUrl: string
  brandingAssetOrigins: readonly string[]
  defaultTenant: string
  defaultLanguage: string
  inactivityIdleMs: number
  inactivityWarningMs: number
}

let boot: Promise<void> | undefined
let resolved: Runtime | undefined
function config() {
  if (!resolved) throw new Error("Runtime configuration unavailable")
  return resolved
}

export const env = {
  get apiBase() { return config().apiBase },
  get dashboardUrl() { return config().dashboardUrl },
  get brandingAssetOrigins() { return config().brandingAssetOrigins },
  get defaultTenant() { return config().defaultTenant },
  get defaultLanguage() { return config().defaultLanguage },
  get inactivityIdleMs() { return config().inactivityIdleMs },
  get inactivityWarningMs() { return config().inactivityWarningMs },
}

function duration(value: unknown, fallback: number) {
  return typeof value === "number" && Number.isFinite(value) && value > 0 ? value : fallback
}

function baseUrl(input: string | undefined, fallback: string) {
  const value = (input?.trim() || fallback).replace(/\/+$/, "")
  if (!value) return ""
  const url = new URL(value, location.origin)
  if (!/^https?:$/.test(url.protocol) || url.username || url.password || url.search || url.hash ||
      /[\\\s]/u.test(value) || value.startsWith("//")) throw new Error("Invalid application URL")
  return value
}

async function readDeployment() {
  const response = await fetch("/config.json", { cache: "no-store", mode: "same-origin" })
  if (!response.ok) throw new Error("Configuration request failed (" + response.status + ")")
  const data: Partial<Runtime & RegionalSettings> & { regional?: Partial<RegionalSettings> } = await response.json()
  configureRegional(data.regional ?? data)
  resolved = {
    apiBase: baseUrl(data.apiBase, ""),
    dashboardUrl: baseUrl(data.dashboardUrl, "http://localhost:5174"),
    defaultLanguage: data.defaultLanguage || "en-US",
    defaultTenant: data.defaultTenant || "root",
    inactivityIdleMs: duration(data.inactivityIdleMs, 600000),
    inactivityWarningMs: duration(data.inactivityWarningMs, 60000),
    brandingAssetOrigins: Array.isArray(data.brandingAssetOrigins)
      ? data.brandingAssetOrigins.filter(value => typeof value === "string") : [],
  }
}

export function loadRuntimeConfig(): Promise<void> {
  boot ??= readDeployment().catch(error => {
    boot = undefined
    throw error
  })
  return boot
}
