export type InactivityPhase = "active" | "warning" | "expired";

import { read, write } from "@/lib/storage";
const scope = "GhaylStack.activity.dashboard.";
const reasonKey = scope + "signedOutReason";
let fallback = 0;
export function evaluateInactivity(now: number, lastActivity: number, idleMs: number, warningMs: number) {
  const remaining = idleMs + warningMs - Math.max(0, now - lastActivity);
  const phase: InactivityPhase = remaining <= 0 ? "expired" : remaining <= warningMs ? "warning" : "active";
  return { phase, secondsLeft: Math.ceil(Math.max(0, Math.min(remaining, warningMs)) / 1000) };
}
export const activityStore = {
  key: scope + "lastActivity",
  get() {
    const seen = Number(read(this.key));
    return Number.isFinite(seen) && seen > 0 ? seen : fallback;
  },
  set(ts: number) { fallback = ts; write(this.key, String(ts)); },
};
export function markSignedOut(reason: string) { write(reasonKey, reason, true); }
export function consumeSignedOutReason() {
  const reason = read(reasonKey, true);
  write(reasonKey, null, true);
  return reason;
}
