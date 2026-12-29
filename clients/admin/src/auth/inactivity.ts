export type InactivityPhase = "active" | "warning" | "expired";

export function evaluateInactivity(now: number, lastActivity: number, idleMs: number, warningMs: number):
  { phase: InactivityPhase, secondsLeft: number } {
  const elapsed = Math.max(0, now - lastActivity)
  if (elapsed >= idleMs + warningMs) return { phase: "expired", secondsLeft: 0 }
  if (elapsed >= idleMs) {
    return { phase: "warning", secondsLeft: Math.ceil((idleMs + warningMs - elapsed) / 1000) }
  }
  return { phase: "active", secondsLeft: Math.ceil(warningMs / 1000) }
}

const key = "GhaylStack.activity.admin.lastActivity"
const reasonKey = "GhaylStack.activity.admin.signedOutReason"
let local = 0

export const activityStore = {
  key,
  get() {
    try {
      const stored = Number(localStorage.getItem(key))
      return Number.isFinite(stored) && stored > 0 ? stored : local
    } catch {
      return local
    }
  },
  set(ts: number) {
    local = ts
    try { localStorage.setItem(key, String(ts)) } catch { /* Keep in-memory activity. */ }
  },
}

export function markSignedOut(reason: string) {
  try { sessionStorage.setItem(reasonKey, reason) } catch { /* No reason persisted. */ }
}

export function consumeSignedOutReason(): string | null {
  try {
    const reason = sessionStorage.getItem(reasonKey)
    sessionStorage.removeItem(reasonKey)
    return reason
  } catch {
    return null
  }
}
