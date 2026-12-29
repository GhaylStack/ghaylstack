import { useCallback, useEffect, useEffectEvent, useState } from "react"
import { activityStore, evaluateInactivity } from "@/auth/inactivity"

type Options = {
    enabled: boolean;
    idleMs: number;
    warningMs: number;
    onExpire: () => void;
};

export function useInactivityTimeout({ enabled, idleMs, warningMs, onExpire }: Options) {
  const [state, setState] = useState(() => evaluateInactivity(0, 0, idleMs, warningMs))
  const expire = useEffectEvent(onExpire)
  const dismiss = useCallback(() => {
    if (!enabled) return
    const now = Date.now()
    if (evaluateInactivity(now, activityStore.get(), idleMs, warningMs).phase === "expired") return
    activityStore.set(now)
    setState(evaluateInactivity(now, now, idleMs, warningMs))
  }, [enabled, idleMs, warningMs])

  useEffect(() => {
    if (!enabled) return
    let expired = false
    let last = activityStore.get()
    if (!last || last > Date.now()) {
      last = Date.now()
      activityStore.set(last)
    }

    function check() {
      if (expired) return
      const now = Date.now()
      const shared = activityStore.get()
      if (shared > last && shared <= now) last = shared
      const next = evaluateInactivity(now, last, idleMs, warningMs)
      setState(prev => prev.phase === next.phase && prev.secondsLeft === next.secondsLeft ? prev : next)
      if (next.phase === "expired") {
        expired = true
        expire()
      }
    }

    function activity() {
      const now = Date.now()
      if (expired || now - last < 1000) return
      if (now - last >= idleMs) {
        check()
        return
      }
      last = now
      activityStore.set(now)
    }

    const events = ["pointerdown", "pointermove", "mousemove", "mousedown", "keydown", "wheel", "touchstart", "touchmove", "scroll"]
    for (const name of events) window.addEventListener(name, activity, { passive: true, capture: true })
    window.addEventListener("storage", check)
    document.addEventListener("visibilitychange", check)
    const timer = window.setInterval(check, 1000)
    queueMicrotask(check)
    return () => {
      expired = true
      window.clearInterval(timer)
      for (const name of events) window.removeEventListener(name, activity, true)
      window.removeEventListener("storage", check)
      document.removeEventListener("visibilitychange", check)
    }
  }, [enabled, idleMs, warningMs])

  return { ...state, dismiss }
}
