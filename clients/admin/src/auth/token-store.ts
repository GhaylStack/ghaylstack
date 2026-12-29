import { decodeJwt } from "./jwt"

const keys = {
  access: "GhaylStack.admin.accessToken",
  refresh: "GhaylStack.admin.refreshToken",
  tenant: "GhaylStack.admin.tenant",
  grants: "GhaylStack.admin.permissions",
}
type StorageKey = keyof typeof keys
type Listener = () => void
const listeners = new Set<Listener>()
let unavailable = false

function read(key: StorageKey): string | null {
  if (unavailable) return null
  try {
    return localStorage.getItem(keys[key]) || null
  } catch {
    return null
  }
}

function write(key: StorageKey, value: string | null) {
  try {
    if (value === null) localStorage.removeItem(keys[key])
    else localStorage.setItem(keys[key], value)
  } catch {
    // A partial write must not expose a previous user's authorization state.
    unavailable = true
    for (const field of [keys.access, keys.refresh, keys.grants]) {
      try { localStorage.removeItem(field) } catch { /* Deny access in this tab. */ }
    }
  }
}

export function cachedPermissions(): string[] | null {
  try {
    const data: unknown = JSON.parse(read("grants") || "null")
    return Array.isArray(data) && data.every(name => typeof name === "string") ? data : null
  } catch {
    return null
  }
}

function readScope() {
  const access = read("access")
  const claims = decodeJwt(access)
  return JSON.stringify([read("tenant"), claims?.tenant, claims?.sub, !!access])
}

let scope = readScope()
let lifetime = new AbortController()
let version = 0

function reconcile() {
  const next = readScope()
  if (next !== scope) {
    const previous = lifetime
    lifetime = new AbortController()
    scope = next
    previous.abort()
    write("grants", null)
  }
  version++
  listeners.forEach(listener => listener())
}

if (typeof window !== "undefined") {
  window.addEventListener("storage", event => {
    if (!event.key || Object.values(keys).includes(event.key)) reconcile()
  })
}

// A rotation in the same account retains both the signal and cached queries.
export function currentSession() {
  if (readScope() !== scope) reconcile()
  return lifetime.signal
}

export const sessionVersion = () => version
export function beginSession(tenant: string, access: string, refresh: string) {
  write("grants", null)
  write("tenant", tenant)
  write("refresh", refresh)
  write("access", access)
  reconcile()
}

export const tokenStore = {
  getAccessToken: () => read("access"),
  getRefreshToken: () => read("refresh"),
  getTenant: () => read("tenant"),
  getPermissions: () => cachedPermissions() ?? [],
  setPermissions(permissions: string[]) {
    write("grants", JSON.stringify(permissions))
    reconcile()
  },
  setTokens(accessToken: string, refreshToken: string) {
    write("refresh", refreshToken)
    write("access", accessToken)
    reconcile()
  },
  setTenant(tenant: string) {
    write("tenant", tenant)
    reconcile()
  },
  clear() {
    write("access", null)
    write("refresh", null)
    write("grants", null)
    reconcile()
  },
  subscribe(listener: Listener) {
    listeners.add(listener)
    return () => { listeners.delete(listener) }
  },
}
