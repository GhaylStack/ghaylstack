import { type InactivityPhase } from "@/auth/inactivity";
type Options = {
    enabled: boolean;
    idleMs: number;
    warningMs: number;
    onExpire: () => void;
};

import {useCallback,useEffect,useEffectEvent,useState} from "react";
import {activityStore,evaluateInactivity} from "./inactivity";
export function useInactivityTimeout({enabled,idleMs,warningMs,onExpire}:Options) {
  const [status,setStatus] = useState<{phase:InactivityPhase;secondsLeft:number}>({phase:"active",secondsLeft:0});
  const expire = useEffectEvent(onExpire);
  const dismiss = useCallback(() => {
    if (enabled) {
      activityStore.set(Date.now());
      setStatus({phase:"active",secondsLeft:0});
    }
  },[enabled]);
  useEffect(() => {
    if (!enabled) return;
    let expired = false;
    let local = activityStore.get();
    if (!local || local > Date.now()) { local = Date.now(); activityStore.set(local); }
    function check() {
      if (expired) return;
      const now = Date.now();
      const shared = activityStore.get();
      if (shared <= now) local = Math.max(local,shared);
      const next = evaluateInactivity(now,local,idleMs,warningMs);
      setStatus(prev => prev.phase === next.phase && prev.secondsLeft === next.secondsLeft ? prev : next);
      if (next.phase === "expired") { expired = true; expire(); }
    }
    function activity() {
      const now = Date.now();
      local = Math.max(local,Math.min(activityStore.get(),now));
      if (!expired && now-local >= 1000 && now-local < idleMs) {
        local = now;
        activityStore.set(now);
      }
    }
    const events = ["pointerdown","mousemove","keydown","wheel","touchstart","scroll"];
    for (const name of events) window.addEventListener(name,activity,{capture:true,passive:true});
    window.addEventListener("storage",check);
    document.addEventListener("visibilitychange",check);
    const tick = setInterval(check,1000);
    check();
    return () => {
      for (const name of events) window.removeEventListener(name,activity,true);
      window.removeEventListener("storage",check);
      document.removeEventListener("visibilitychange",check);
      clearInterval(tick);
    };
  },[enabled,idleMs,warningMs]);
  return {...status,dismiss};
}
